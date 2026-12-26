using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;
using SherpaOnnx;

namespace Hibiki {
    // Keep the local recognizer and the translator on the same language for a session.
    sealed class SpokenLanguage {
        public static readonly SpokenLanguage Japanese=new SpokenLanguage("ja","日语");
        public static readonly SpokenLanguage English=new SpokenLanguage("en","英语");
        public readonly string Code,Name;
        SpokenLanguage(string code,string name){Code=code;Name=name;}
        public static SpokenLanguage ForCode(string code){return code==English.Code?English:Japanese;}
        public override string ToString(){return Name;}
    }
    public sealed class Segment {
        public int Index,Revision;
        public long Start,Submitted;
        public string SourceText,Previous;
        public bool Final;
    }
    // The detector runs on 32 ms frames. Each partial retranscribes the same speech
    // from its start, so a translation can be revised as more words arrive.
    sealed class Speech : IDisposable {
        readonly OfflineRecognizer recognizer;
        readonly VoiceActivityDetector vad;
        readonly int interval,limit,firstUpdate;
        readonly List<float[]> frames=new List<float[]>();
        readonly Queue<float[]> preroll=new Queue<float[]>();
        readonly Action<Segment> emit;
        readonly SpokenLanguage language;
        int next,index,version;
        string previous="",last="";
        long onset;
        public Speech(bool quick,SpokenLanguage sourceLanguage,Action<Segment> output) {
            emit=output;language=sourceLanguage;
            interval=quick?51:82;limit=quick?244:294;
            firstUpdate=quick?37:interval;next=firstUpdate;
            var c=new OfflineRecognizerConfig();
            c.FeatConfig.SampleRate=16000;c.FeatConfig.FeatureDim=80;
            c.ModelConfig.SenseVoice.Model="model.int8.onnx";
            c.ModelConfig.SenseVoice.Language=language.Code;
            c.ModelConfig.SenseVoice.UseInverseTextNormalization=1;
            c.ModelConfig.Tokens="tokens.txt";
            c.ModelConfig.NumThreads=Math.Min(4,Math.Max(1,Environment.ProcessorCount/3));
            c.ModelConfig.Provider="cpu";
            recognizer=new OfflineRecognizer(c);
            var v=new VadModelConfig();
            v.SileroVad.Model="silero_vad.onnx";v.SileroVad.Threshold=0.43f;
            v.SileroVad.MinSilenceDuration=quick?.19f:.33f;
            v.SileroVad.MinSpeechDuration=.12f;v.SileroVad.WindowSize=512;
            v.SileroVad.MaxSpeechDuration=25.0f;v.SampleRate=16000;v.NumThreads=1;
            vad=new VoiceActivityDetector(v,32);
        }
        string Clean(string text) {
            string result=Regex.Replace(text,@"<\|.*?\|>","").Trim();
            if(language==SpokenLanguage.English) {
                result=Regex.Replace(result,@"\s+"," ");
                result=Regex.Replace(result,@"\s+([,.;:!?%])","$1");
                return Regex.Replace(result,@"(?<=[a-zA-Z])\s*['’]\s*(?=[a-zA-Z])","'");
            }
            return Regex.Replace(result,@"(?<=[\u3000-\u9fff])\s+|\s+(?=[\u3000-\u9fff])","");
        }
        void Decode(int count,bool final,long ms) {
            if(count<7)return;
            var audio=new float[count*512+1600];float peak=.0001f;
            for(int i=0;i<count;i++){
                var frame=frames[i];Array.Copy(frame,0,audio,512*i,512);
                foreach(var s in frame)peak=Math.Max(peak,Math.Abs(s));
            }
            if(peak<.0005f)return;
            float gain=Math.Min(12,.8f/peak);
            for(int i=0;i<audio.Length;i++)audio[i]*=gain;
            string sourceText;
            using(var stream=recognizer.CreateStream()){
                stream.AcceptWaveform(16000,audio);
                recognizer.Decode(stream);
                sourceText=Clean(stream.Result.Text);
            }
            if(!final)sourceText=sourceText.TrimEnd('。','？','！','?','!', '、','.',',');
            if(!Regex.IsMatch(sourceText,@"[\p{L}\p{N}]"))sourceText="";
            if(sourceText.Length==0 && final)sourceText=last;
            if(sourceText.Length==0 || (sourceText==last && !final))return;
            if(!final && sourceText.Length<2)return;
            // A final full stop alone need not trigger a second paid translation.
            if(sourceText!=last && !(language==SpokenLanguage.English && final && sourceText==last+"."))++version;
            last=sourceText;
            emit(new Segment{Index=index,Revision=version,Start=onset,Submitted=ms,SourceText=sourceText,Previous=previous,Final=final});
            if(final) {
                int contextSize=language==SpokenLanguage.English?220:90;
                previous=sourceText.Substring(Math.Max(0,sourceText.Length-contextSize));
            }
        }
        int Boundary(){
            // Prefer a nearby quiet 32 ms interval to cutting through a syllable.
            int best=frames.Count-1;double score=Double.MaxValue;
            for(int i=frames.Count-13;i<frames.Count-1;++i) {
                double rms=0;
                foreach(float s in frames[i])rms+=s*s;
                if(rms<score){best=i+1;score=rms;}
            }
            return best;
        }
        void End(int cut,long ms){
            Decode(cut,true,ms);
            frames.RemoveRange(0,cut);index++;version=0;last="";next=firstUpdate;
            onset=Math.Max(0,ms-frames.Count*32);
        }
        public void Feed(float[] frame,long ms) {
            vad.AcceptWaveform(frame);
            bool talking=vad.IsSpeechDetected();
            while(!vad.IsEmpty())vad.Pop();
            if(frames.Count==0 && !talking){
                preroll.Enqueue(frame);if(preroll.Count>10)preroll.Dequeue();return;
            }
            if(frames.Count==0) {
                frames.AddRange(preroll);preroll.Clear();
                onset=Math.Max(0,ms-frames.Count*32);
            }
            frames.Add(frame);
            if(!talking){
                // Keep up to 160 ms from the trailing pause for English word onsets.
                if(language==SpokenLanguage.English)
                    for(int i=Math.Max(0,frames.Count-5);i<frames.Count;i++)preroll.Enqueue(frames[i]);
                End(frames.Count,ms);
            }
            else if(frames.Count>=limit)End(Boundary(),ms);
            else if(frames.Count>=next){
                if(limit-next>18)Decode(frames.Count,false,ms);
                next+=interval;
            }
        }
        public void Dispose(){vad.Dispose();recognizer.Dispose();}
    }

    sealed class Session {
        readonly CancellationTokenSource stop=new CancellationTokenSource();
        readonly BlockingCollection<float[]> queue=new BlockingCollection<float[]>(70);
        readonly SemaphoreSlim slots=new SemaphoreSlim(3);
        readonly string key,glossary;
        readonly SpokenLanguage language;
        readonly int pid;
        readonly bool fast;
        readonly Stopwatch clock=new Stopwatch();
        public double Level;
        public long Time {get{return clock.ElapsedMilliseconds;}}
        public Action<string> Notice,Failure;
        public Action Listening;
        public Action<Segment> Recognized;
        public Action<Segment,string,long,bool> Translated;
        public Action<Segment,string> Missed;
        long cooldown;
        int currentIndex=-1,currentVersion=-1;
        volatile bool failed;
        public Session(string apiKey,int source,bool quick,SpokenLanguage sourceLanguage,string terms){
            key=apiKey;pid=source;fast=quick;language=sourceLanguage;glossary=terms;
        }
        public void Stop(){stop.Cancel();clock.Stop();}
        void Fatal(string error){
            if(!failed && !stop.IsCancellationRequested){failed=true;Failure(error);Stop();}
        }
        public void Start(){
            Task.Run(async delegate{
                try{await DeepSeek.Check(key,stop.Token).ConfigureAwait(false);}
                catch(ApiError ex){if(ex.Code==401 || ex.Code==403 || ex.Code==402)Fatal(ex.Message);}
                catch{}
            });
            Task.Factory.StartNew(Run, CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        }
        void Run(){
            try {
                using(var speech=new Speech(fast,language,OnText)){
                    if(stop.IsCancellationRequested)return;
                    Task.Factory.StartNew(Record,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
                    int frame=0;
                    foreach(var a in queue.GetConsumingEnumerable(stop.Token)){
                        if(stop.IsCancellationRequested)break;
                        if(++frame%3==0) {
                            double sum=0;foreach(var n in a)sum+=n*n;
                            Level=Math.Min(1,Math.Sqrt(sum/a.Length)*8.0);
                        }
                        speech.Feed(a,Math.Max(0,Time-queue.Count*32));
                    }
                }
            } catch(OperationCanceledException){}
            catch(Exception ex){ Fatal("本地语音识别启动失败，请检查 assets 文件夹是否完整。（"+ex.GetType().Name+"）"); }
        }
        void Record(){
            try{
                Capture.Read(pid,stop.Token,()=>{clock.Start();Listening();},a=>{
                    if(!queue.TryAdd(a)){
                        float[] unused;
                        while(queue.Count>8)queue.TryTake(out unused);
                        queue.TryAdd(a);Notice("识别速度跟不上，已跳到最近的声音。");
                    }
                });
            } catch(OperationCanceledException){}
            catch(Exception ex){
                Fatal(ex.Message.StartsWith("浏览器")?ex.Message:
                    (pid>0?"无法读取浏览器声音，请重新选择浏览器或改用系统声音。":"无法读取系统声音，请检查默认播放设备。")+"  ("+ex.HResult.ToString("X")+")");
            }
        }
        void OnText(Segment s){
            if(stop.IsCancellationRequested)return;
            Recognized(s);
            if(s.Index==currentIndex && s.Revision==currentVersion)return;
            currentIndex=s.Index;currentVersion=s.Revision;
            Translate(s);
        }
        async void Translate(Segment s){
            var token=stop.Token;
            bool acquired=false;
            try {
                if(Time<Interlocked.Read(ref cooldown)){Missed(s,"请求限速，稍后恢复");return;}
                acquired=await slots.WaitAsync(s.Final?1200:25,token).ConfigureAwait(false);
                if(!acquired){Missed(s,"网络拥堵，已跳过");return;}
                long first=-1;
                var value=await DeepSeek.Stream(key,language,s.SourceText,s.Previous,glossary,x=>{
                    if(first<0)first=Time-s.Start;
                    if(!token.IsCancellationRequested)Translated(s,x,first,false);
                },token).ConfigureAwait(false);
                if(!token.IsCancellationRequested)Translated(s,value,first,true);
            }catch(Exception ex){
                if(token.IsCancellationRequested)return;
                var err=ex as ApiError;
                if(err!=null){
                    if(err.Code==401 || err.Code==402 || err.Code==403 || err.Code==400 || err.Code==422){Fatal(err.Message);return;}
                    if(err.Code==429)Interlocked.Exchange(ref cooldown,Time+4500);
                }
                string error=DeepSeek.Explain(ex);Missed(s,error);Notice(error);
            }finally{if(acquired)slots.Release();}
        }
    }
}
