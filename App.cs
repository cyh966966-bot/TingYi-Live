using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Windows.Input;
using Microsoft.Win32;

[assembly:AssemblyTitle("听译 · YouTube 直播字幕")]
[assembly:AssemblyVersion("1.1.0.0")]
namespace Hibiki {
    static class App {
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool SetDllDirectory(string dir);
        public static void Setup(string folder){
            Environment.CurrentDirectory=folder;
            SetDllDirectory(folder);
            AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>new AssemblyName(e.Name).Name=="sherpa-onnx"?
                Assembly.LoadFrom(System.IO.Path.Combine(folder,"sherpa-onnx.dll")):null;
        }
        public static Window Layout(string name){
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name+".xaml"))
                return (Window)XamlReader.Load(stream);
        }
        [STAThread] public static void Main(){
            try{
                var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
                Setup(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"assets"));
                var view=new View();app.Run(view.Window);
            }catch(Exception e){
                MessageBox.Show("无法启动听译。请保留程序旁边的 assets 文件夹，并确认使用 Windows 11 64 位。\n"+e.GetType().Name,"听译",MessageBoxButton.OK,MessageBoxImage.Error);
            }
        }
    }
    class Row {
        public Border Box;
        public TextBlock Original,Translation;
        public string SourceText="",Zh="",Time;
        public int Requested,Shown,Index;
        public bool Settled,HasLatency;
        public double Seconds;
        public Row(string time){
            Time=time;
            Box=new Border{BorderThickness=new Thickness(0,0,0,1),BorderBrush=View.ColorOf("#EBEEF5"),Padding=new Thickness(0,14,0,14)};
            var g=new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(87)});g.ColumnDefinitions.Add(new ColumnDefinition());
            var stamp=new TextBlock{Text=time,FontFamily=new FontFamily("Consolas"),Foreground=View.ColorOf("#7783A1"),FontSize=13,Margin=new Thickness(0,5,0,0)};
            g.Children.Add(stamp);
            var words=new StackPanel();
            Translation=new TextBlock{Text="翻译中…",FontSize=17,Foreground=View.ColorOf("#9EA8BE"),FontWeight=FontWeights.DemiBold,TextWrapping=TextWrapping.Wrap};
            Original=new TextBlock{FontSize=14,FontFamily=new FontFamily("Yu Gothic UI,Microsoft YaHei UI"),Foreground=View.ColorOf("#687594"),Margin=new Thickness(0,5,0,0),TextWrapping=TextWrapping.Wrap};
            words.Children.Add(Translation);words.Children.Add(Original);
            Grid.SetColumn(words,1);g.Children.Add(words);Box.Child=g;
        }
    }
    class View {
        public readonly Window Window=App.Layout("Main");
        readonly Options prefs=Options.Load();
        public readonly Overlay Floating;
        readonly List<Row> all=new List<Row>();
        readonly Dictionary<int,Row> live=new Dictionary<int,Row>();
        readonly DispatcherTimer pulse=new DispatcherTimer();
        readonly double[] levels=new double[58];
        readonly List<Rectangle> bars=new List<Rectangle>();
        Session session;
        int latest=-1,discard=-1,tick;
        long lastSound,noticeUntil;
        bool listening;
        string key;
        ComboBox Sources,Speed,Spoken;
        SpokenLanguage language;
        StackPanel rows;
        ScrollViewer scroll;
        public static SolidColorBrush ColorOf(string color){
            var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));b.Freeze();return b;
        }
        T Get<T>(string id) where T:class{return Window.FindName(id) as T;}
        TextBlock Txt(string name){return Get<TextBlock>(name);}
        Button Btn(string name){return Get<Button>(name);}
        void On(string name,Action action){Btn(name).Click+=(s,e)=>action();}
        public View(){
            key=Vault.Read();Floating=new Overlay(prefs);
            Floating.Dismiss=()=>{if(!Floating.PreviewMode){prefs.Float=false;UpdatePreferences();}};
            Window.MaxHeight=SystemParameters.WorkArea.Height;
            Window.MaxWidth=SystemParameters.WorkArea.Width;
            Get<Grid>("Bar").MouseLeftButtonDown+=(s,e)=>{
                if(e.ClickCount==2){Maximize();return;}
                if(e.LeftButton==MouseButtonState.Pressed)Window.DragMove();
            };
            On("Min",()=>Window.WindowState=WindowState.Minimized);
            On("Max",Maximize);On("Exit",()=>Window.Close());
            Window.Closing+=(s,e)=>{if(session!=null)session.Stop();pulse.Stop();Floating.Close();prefs.Speed=Speed.SelectedIndex;prefs.Save();};
            Window.SizeChanged+=(s,e)=>Txt("Status").MaxWidth=Math.Max(300,Window.ActualWidth-230);
            rows=Get<StackPanel>("Rows");scroll=Get<ScrollViewer>("Scroll");
            Sources=Get<ComboBox>("Source");Speed=Get<ComboBox>("Speed");Speed.SelectedIndex=prefs.Speed;
            Spoken=Get<ComboBox>("Spoken");
            Spoken.ItemsSource=new[]{SpokenLanguage.Japanese,SpokenLanguage.English};
            language=SpokenLanguage.ForCode(prefs.SourceCode);
            Spoken.SelectedItem=language;
            Txt("FromLanguage").Text=language.Name;
            Spoken.SelectionChanged+=(s,e)=>{
                var chosen=Spoken.SelectedItem as SpokenLanguage;
                if(chosen==null || session!=null || chosen==language)return;
                language=chosen;
                prefs.SourceCode=language.Code;prefs.Save();
                Txt("FromLanguage").Text=language.Name;
                Txt("Latency").Text="首字延迟  —";
                if(Floating.IsVisible && Floating.PreviewMode)Preview();
            };
            Sources.SelectionChanged+=(s,e)=>{if(session==null)Ready();};
            Refresh(false);On("Refresh",()=>Refresh(true));
            On("Settings",()=>ShowSettings());
            On("Toggle",()=>{if(session==null)Begin();else Stop();});
            On("Bilingual",()=>{prefs.Bilingual=!prefs.Bilingual;UpdatePreferences();if(Floating.IsVisible)Redisplay();});
            On("Float",()=>{prefs.Float=!prefs.Float;UpdatePreferences();if(prefs.Float)Redisplay();else Floating.Clear();});
            On("Preview",Preview);
            On("Export",Export);
            On("Clear",()=>{
                if(MessageBox.Show(Window,"清空窗口里的字幕记录？已导出的文件会保留。","清空记录",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
                if(live.Count>0)discard=Math.Max(discard,live.Keys.Max());
                rows.Children.Clear();all.Clear();live.Clear();Floating.Clear();UpdateCount();
            });
            DrawWave();StyleButtons();Ready();UpdateCount();
            pulse.Interval=TimeSpan.FromMilliseconds(85);pulse.Tick+=(s,e)=>Tick();pulse.Start();
        }
        void Maximize(){Window.WindowState=Window.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;}
        void Refresh(bool manual){
            int old=Sources.SelectedItem is AudioSource?((AudioSource)Sources.SelectedItem).Id:-1;
            var sources=AudioSource.List();
            Sources.ItemsSource=sources;
            Sources.SelectedItem=sources.FirstOrDefault(x=>x.Id==old && old>0)??sources[0];
            if(manual && sources.Count==1)Status("没找到浏览器窗口。请打开直播后点刷新，或直接使用系统声音。",true);
        }
        void StyleButtons(){
            Action<string,bool> set=(id,on)=>{
                Btn(id).Background=ColorOf(on?"#ECF0FF":"#F6F7FA");
                Btn(id).Foreground=ColorOf(on?"#3F54AD":"#626F88");
            };
            set("Bilingual",prefs.Bilingual);set("Float",prefs.Float);
            Txt("BiText").Text=prefs.Bilingual?"双语":"中文";
            Btn("Float").ToolTip=prefs.Float?"悬浮字幕已开启，点击关闭":"点击开启置顶字幕";
        }
        void UpdatePreferences(){
            prefs.Speed=Speed.SelectedIndex;prefs.Save();StyleButtons();
            foreach(var row in all)if(row.Original!=null)row.Original.Visibility=prefs.Bilingual?Visibility.Visible:Visibility.Collapsed;
        }
        public void Preview(){
            string example=language==SpokenLanguage.English?"Good evening, everyone. Thanks for joining the stream!":"みなさん、こんばんは。今日は来てくれてありがとう！";
            Floating.Put(example,"大家晚上好，谢谢大家今天来看直播！",true);
        }
        void Redisplay(){
            var r=all.LastOrDefault(x=>x.Zh.Length>0);
            if(r==null || session==null)Preview();else Floating.Put(r.SourceText,r.Zh,false);
        }
        void Status(string s,bool warn){
            Txt("Status").Text=s;Txt("Status").ToolTip=s;
            Txt("Status").Foreground=ColorOf(warn?"#B95136":"#63718C");
            Get<Ellipse>("Health").Fill=ColorOf(warn?"#E59754":"#16AE88");
        }
        void Ready(){
            bool set=!string.IsNullOrEmpty(key);
            Txt("State").Text=set?"准备就绪":"等待配置密钥";
            Get<Ellipse>("Dot").Fill=ColorOf(set?"#66E0C0":"#FFC978");
            var source=Sources.SelectedItem as AudioSource;
            bool system=source!=null && source.Id==0;
            if(!set)Status("打开设置，添加 DeepSeek API 密钥即可开始。",true);
            else if(system)Status("系统声音会包含所有应用。打开浏览器后可点刷新，单独选择浏览器。",true);
            else Status("本地语音识别    ·    DeepSeek Flash    ·    密钥已加密保存",false);
        }
        void Active(bool value){
            foreach(string name in new[]{"Refresh","Settings"})Btn(name).IsEnabled=!value;
            Spoken.IsEnabled=Speed.IsEnabled=Sources.IsEnabled=!value;
            Btn("Toggle").Background=ColorOf(value?"#434F70":"#F34356");
            Get<System.Windows.Shapes.Path>("Play").Data=Geometry.Parse(value?"M0,0 H13 V13 H0 Z":"M0,0 L13,8 0,16 Z");
            Txt("PlayText").Text=value?"停止翻译":"开始翻译";
            Txt("Hint").Text=value?"正在收听"+language.Name+"直播…":"播放 YouTube 直播，点击「开始翻译」";
            Txt("Sub").Text=value?"请保持直播有声，检测到说话后将自动出字幕":"直接听取浏览器声音，无需开启 YouTube 字幕";
            Btn("Preview").Visibility=value?Visibility.Collapsed:Visibility.Visible;
            Txt("Duration").Text="";
        }
        void Post(Session expected,Action act){
            if(Window.Dispatcher.HasShutdownStarted)return;
            Window.Dispatcher.BeginInvoke(new Action(()=>{if(session==expected)act();}));
        }
        void Begin(){
            if(string.IsNullOrEmpty(key)){ShowSettings();if(string.IsNullOrEmpty(key))return;}
            var source=Sources.SelectedItem as AudioSource;
            if(source==null)return;
            string[] files={"model.int8.onnx","tokens.txt","sherpa-onnx-c-api.dll","sherpa-onnx.dll","onnxruntime.dll","silero_vad.onnx"};
            if(files.Any(f=>!File.Exists(f))){Status("语音组件缺失，请把 assets 文件夹和听译放在同一目录。",true);return;}
            if(source.Id==0 && MessageBox.Show(Window,"当前选中了系统声音，所有应用播放的语音都可能被转成文字发给 DeepSeek。请先暂停其他音源。\n\n继续使用系统声音吗？","确认声音来源",MessageBoxButton.OKCancel,MessageBoxImage.Information)!=MessageBoxResult.OK)return;
            var current=new Session(key,source.Id,Speed.SelectedIndex==0,language,prefs.GetTerms(language));
            session=current;lastSound=0;noticeUntil=0;latest=-1;discard=-1;live.Clear();
            Active(true);Txt("State").Text="加载本地模型";Txt("Latency").Text="首字延迟  —";
            Status("正在加载"+language.Name+"识别模型并连接 DeepSeek…",false);
            Floating.Clear();
            current.Failure=x=>Post(current,()=>{Stop();Status(x,true);});
            current.Notice=x=>Post(current,()=>{Status(x,true);noticeUntil=current.Time+5000;});
            current.Listening=()=>Post(current,()=>{
                listening=true;Txt("State").Text="正在收听";LiveStatus();
                if(prefs.Float)Floating.Put("","正在收听"+language.Name+"  ·  拖动这里可移动字幕",false);
            });
            current.Recognized=s=>Post(current,()=>Recognize(s));
            current.Translated=(s,v,t,final)=>Post(current,()=>Translate(s,v,t,final));
            current.Missed=(s,msg)=>Post(current,()=>{
                Row r;if(!live.TryGetValue(s.Index,out r) || s.Revision<r.Requested)return;
                if(r.Zh==""){r.Translation.Text=msg;r.Translation.Foreground=ColorOf("#B95136");}
            });
            current.Start();
        }
        void Stop(){
            var old=session;session=null;if(old!=null)old.Stop();
            listening=false;Floating.Clear();Active(false);Ready();
            foreach(var r in live.Values)if(r.Translation!=null && r.Zh=="" && r.Translation.Text=="翻译中…")r.Translation.Text="翻译已停止";
            live.Clear();Array.Clear(levels,0,levels.Length);
        }
        void LiveStatus(){
            bool noSound=session.Time-lastSound>5600;
            if(noSound)Status("没有检测到声音，请检查是否静音或切换声音来源。",true);
            else Status("本地"+language.Name+"识别    ·    DeepSeek Flash 流式翻译    ·    仅发送文字",false);
        }
        static string Clock(long ms){var t=TimeSpan.FromMilliseconds(ms);return ((int)t.TotalHours).ToString("00")+t.ToString(@"\:mm\:ss");}
        void DrawWave(){
            var wave=Get<Grid>("Wave");
            for(int i=0;i<levels.Length;i++){
                wave.ColumnDefinitions.Add(new ColumnDefinition());
                var rect=new Rectangle{Width=3,RadiusX=1.5,RadiusY=1.5,VerticalAlignment=VerticalAlignment.Center};
                rect.Fill=ColorOf(i<10?"#798DBD":i<22?"#91A9F4":i<34?"#B4A4FE":i<45?"#E38BCC":"#FC7787");
                rect.Opacity=.2+.74*Math.Sin(i*Math.PI/levels.Length);
                Grid.SetColumn(rect,i);wave.Children.Add(rect);bars.Add(rect);
            }
            PaintWave(false);
        }
        void PaintWave(bool liveNow){
            for(int i=0;i<bars.Count;i++){
                var x=i*1.0/bars.Count;
                double peak=Math.Exp(-Math.Pow((x-.31)*8,2))+.65*Math.Exp(-Math.Pow((x-.66)*9,2))+.22*Math.Exp(-Math.Pow((x-.85)*11,2));
                bars[i].Height=liveNow?4+levels[i]*64:4+(6+peak*49)*(.44+.56*Math.Sin(i*9.4+i*.92)*Math.Sin(i*2.14));
            }
        }
        void Tick(){
            if(session==null || !listening){if(tick!=0){PaintWave(false);tick=0;}return;}
            tick++;double level=session.Level;
            if(level>.003)lastSound=session.Time;
            Array.Copy(levels,1,levels,0,levels.Length-1);levels[levels.Length-1]=Math.Sqrt(level);PaintWave(true);
            if(tick%6==1){
                Txt("Duration").Text=Clock(session.Time);
                if(session.Time>noticeUntil)LiveStatus();
            }
        }
        bool AtBottom(){return scroll.ScrollableHeight-scroll.VerticalOffset<36;}
        void UpdateCount(){
            Get<StackPanel>("Empty").Visibility=all.Count>0?Visibility.Collapsed:Visibility.Visible;
            Txt("Count").Text=all.Count==0?"":all.Count+" 条";
            Btn("Export").IsEnabled=Btn("Clear").IsEnabled=all.Count>0;
        }
        public void Recognize(Segment s){
            if(s.Index<=discard)return;
            bool follow=AtBottom();Row r;
            if(!live.TryGetValue(s.Index,out r)){
                r=new Row(Clock(s.Start)){Index=s.Index};live.Add(s.Index,r);all.Add(r);
                rows.Children.Add(r.Box);
                if(rows.Children.Count>160){
                    rows.Children.RemoveAt(0);var older=all[all.Count-161];Row oldRow;
                    if(live.TryGetValue(older.Index,out oldRow) && oldRow==older)live.Remove(older.Index);
                    older.Box=null;older.Original=null;older.Translation=null;
                }
                UpdateCount();
            }
            if(r.Original==null || s.Revision<r.Requested)return;
            r.Requested=s.Revision;r.SourceText=s.SourceText;r.Original.Text=s.SourceText;
            r.Original.Visibility=prefs.Bilingual?Visibility.Visible:Visibility.Collapsed;
            if(follow)scroll.ScrollToEnd();
        }
        public void Translate(Segment s,string value,long ms,bool complete){
            Row r;
            if(!live.TryGetValue(s.Index,out r) || s.Revision<r.Shown || r.Translation==null)return;
            if(s.Revision>r.Shown && !complete && r.Zh.Length>0 && value.Length<r.Zh.Length)return;
            bool follow=AtBottom();
            r.Shown=s.Revision;r.Zh=value;r.Translation.Text=value;r.Settled=complete;
            r.Translation.Foreground=ColorOf("#18213A");
            if(s.Index>=latest){
                latest=s.Index;
                if(!r.HasLatency){r.Seconds=ms/1000.0;r.HasLatency=true;Txt("Latency").Text="首字延迟  "+r.Seconds.ToString("0.00")+" 秒";}
                if(prefs.Float)Floating.Put(s.SourceText,value,false);
            }
            if(follow)scroll.ScrollToEnd();
        }
        void Export(){
            var dialog=new SaveFileDialog{Title="导出双语字幕",Filter="UTF-8 文本|*.txt",FileName="听译 "+DateTime.Now.ToString("yyyy-MM-dd HHmmss")+".txt"};
            if(dialog.ShowDialog(Window)!=true)return;
            try{
                var result=new StringBuilder();
                foreach(var r in all)result.AppendLine("["+r.Time+"] "+r.Zh).AppendLine(r.SourceText).AppendLine();
                File.WriteAllText(dialog.FileName,result.ToString(),new UTF8Encoding(true));Status("字幕已导出。",false);
            }catch{Status("导出失败，请选择一个可写入的文件夹。",true);}
        }
        public Window SettingsDialog(){
            var dialog=App.Layout("Settings");dialog.Resources=Window.Resources;
            var box=(PasswordBox)dialog.FindName("Key");
            var help=(TextBlock)dialog.FindName("Report");
            var terms=(TextBox)dialog.FindName("Glossary");terms.Text=prefs.GetTerms(language);
            ((TextBlock)dialog.FindName("TermsTitle")).Text=language.Name+"专有名词";
            ((TextBlock)dialog.FindName("TermsHint")).Text="每种语言单独保存，每行一组。如「"+(language==SpokenLanguage.English?"Sky City = 天空城":"勇者くん = 小勇者")+"」。";
            var size=(Slider)dialog.FindName("Size");var alpha=(Slider)dialog.FindName("Alpha");
            var test=(Button)dialog.FindName("Verify");var forget=(Button)dialog.FindName("Forget");
            string baseKey=key;
            Action values=()=>{
                ((TextBlock)dialog.FindName("SizeValue")).Text=size.Value.ToString("0");
                ((TextBlock)dialog.FindName("AlphaValue")).Text=alpha.Value.ToString("0")+"%";
            };
            size.ValueChanged+=(s,e)=>values();alpha.ValueChanged+=(s,e)=>values();
            size.Value=prefs.Size;alpha.Value=prefs.Alpha;values();
            help.Text=baseKey==""?"粘贴密钥，使用当前 Windows 账户加密保存。":"已加密保存。留空沿用当前密钥，输入新密钥可替换。";
            forget.IsEnabled=baseKey!="";
            forget.Click+=(s,e)=>{baseKey="";box.Clear();forget.IsEnabled=false;help.Text="点击保存后将移除密钥。";};
            Func<string> read=()=>string.IsNullOrWhiteSpace(box.Password)?baseKey:box.Password.Trim();
            test.Click+=async (s,e)=>{
                test.IsEnabled=false;help.Text="正在验证密钥…";
                try{await DeepSeek.Check(read(),CancellationToken.None);help.Text="验证通过，可以连接 DeepSeek。";}
                catch(Exception ex){help.Text=DeepSeek.Explain(ex);}
                finally{test.IsEnabled=true;}
            };
            ((Button)dialog.FindName("Save")).Click+=(s,e)=>{
                string k=read();
                if(k!="" && !System.Text.RegularExpressions.Regex.IsMatch(k,@"^sk-[a-zA-Z0-9_\-]{12,160}$")){help.Text="密钥格式不正确，请重新输入。";return;}
                try{Vault.Save(k);}catch{help.Text="保存失败，请检查文件夹是否可写。";return;}
                key=k;prefs.Size=(int)size.Value;prefs.Alpha=(int)alpha.Value;
                prefs.SetTerms(language,terms.Text.Trim());UpdatePreferences();dialog.DialogResult=true;
            };
            return dialog;
        }
        void ShowSettings(){
            var d=SettingsDialog();d.Owner=Window;Floating.Clear();d.ShowDialog();Ready();
        }
    }
}
