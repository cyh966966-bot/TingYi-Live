using System;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Runtime.InteropServices;

namespace Hibiki {
    class Options {
        public int Size=31,Alpha=79,Speed=0;
        public bool Bilingual=true,Float=true;
        public string Terms="",EnglishTerms="",SourceCode="ja";
        public string GetTerms(SpokenLanguage language){
            return language==SpokenLanguage.English?EnglishTerms:Terms;
        }
        public void SetTerms(SpokenLanguage language,string text){
            if(language==SpokenLanguage.English)EnglishTerms=text;else Terms=text;
        }
        public double Left=-99999,Bottom=-99999;
        public void Save(){
            try{ File.WriteAllText("options.json",new JavaScriptSerializer().Serialize(this)); }catch{}
        }
        public static Options Load(){
            try{
                var o=new JavaScriptSerializer().Deserialize<Options>(File.ReadAllText("options.json"));
                if(o.Size>=18 && o.Size<=48 && o.Alpha>=20 && o.Alpha<=100 && o.Speed>=0 && o.Speed<=1)return o;
            }catch{}
            return new Options();
        }
    }
    sealed class Overlay : Window {
        readonly Options prefs;
        readonly Border shell=new Border{CornerRadius=new CornerRadius(12),Padding=new Thickness(32,13,32,15)};
        readonly TextBlock original=Line(false),cn=Line(true);
        readonly DispatcherTimer timer=new DispatcherTimer();
        double bottom;
        public Action Dismiss;
        public bool PreviewMode;
        static TextBlock Line(bool primary) {
            return new TextBlock {
                Foreground=primary?Brushes.White:View.ColorOf("#D1D7E6"),
                FontFamily=new FontFamily(primary?"Microsoft YaHei UI":"Yu Gothic UI,Microsoft YaHei UI"),
                FontWeight=primary?FontWeights.Bold:FontWeights.Normal,TextAlignment=TextAlignment.Center,
                TextWrapping=TextWrapping.Wrap,
                Effect=new DropShadowEffect{Opacity=.8,BlurRadius=4,ShadowDepth=1,Direction=270}
            };
        }
        public Overlay(Options options) {
            prefs=options;Title="听译悬浮字幕";WindowStyle=WindowStyle.None;AllowsTransparency=true;
            Background=Brushes.Transparent;ShowInTaskbar=false;Topmost=true;ShowActivated=false;
            ResizeMode=ResizeMode.NoResize;SizeToContent=SizeToContent.Height;
            Width=Math.Min(1020,SystemParameters.WorkArea.Width*.78);
            var grid=new Grid();
            var lines=new StackPanel();
            lines.Children.Add(original);lines.Children.Add(cn);
            shell.Child=lines;grid.Children.Add(shell);
            var close=new Button{
                Content="×",HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,
                FontSize=19,Width=27,Height=27,Background=Brushes.Transparent,Foreground=Brushes.White,
                BorderThickness=new Thickness(0),Margin=new Thickness(4),Opacity=0,Cursor=Cursors.Hand,
                ToolTip="关闭悬浮字幕"
            };
            close.Click+=(s,e)=>{Hide();timer.Stop();if(Dismiss!=null)Dismiss();};
            grid.Children.Add(close);
            MouseEnter+=(s,e)=>close.Opacity=1;
            MouseLeave+=(s,e)=>close.Opacity=0;
            shell.Cursor=Cursors.SizeAll;
            shell.MouseLeftButtonDown+=(s,e)=>{
                if(e.LeftButton!=MouseButtonState.Pressed)return;
                try{DragMove();}catch{}
                prefs.Left=Left;prefs.Bottom=bottom=Top+ActualHeight;prefs.Save();
            };
            Content=grid;
            SizeChanged+=(s,e)=>Top=bottom-e.NewSize.Height;
            timer.Interval=TimeSpan.FromSeconds(6);
            timer.Tick+=(s,e)=>{if(!IsMouseOver){Hide();timer.Stop();}};
            ResetPosition();
        }
        public void ResetPosition() {
            Rect area=SystemParameters.WorkArea;
            Left=area.X+(area.Width-Width)/2;
            bottom=area.Bottom-88;
            if(prefs.Left>SystemParameters.VirtualScreenLeft-Width+80 && prefs.Left<SystemParameters.VirtualScreenLeft+SystemParameters.VirtualScreenWidth-80 &&
                prefs.Bottom>SystemParameters.VirtualScreenTop+60 && prefs.Bottom<SystemParameters.VirtualScreenTop+SystemParameters.VirtualScreenHeight+12){
                Left=prefs.Left;bottom=prefs.Bottom;
            }
            Top=bottom-110;
        }
        public void Put(string sourceText,string zh,bool preview){
            PreviewMode=preview;
            shell.Background=new SolidColorBrush(Color.FromArgb((byte)(prefs.Alpha*255/100),12,16,28));
            original.FontSize=Math.Round(prefs.Size*.63);cn.FontSize=prefs.Size;
            original.Visibility=prefs.Bilingual && sourceText!=""?Visibility.Visible:Visibility.Collapsed;
            original.Margin=new Thickness(0,0,0,4);original.Text=sourceText;cn.Text=zh;
            timer.Stop();
            if(!IsVisible){Show();UpdateLayout();Top=bottom-ActualHeight;}
            timer.Start();
        }
        public void Clear(){timer.Stop();Hide();}
    }
}
