using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using UniformGridAlias = System.Windows.Controls.Primitives.UniformGrid;
using Forms = System.Windows.Forms;

partial class Program
{
    [DllImport("user32",SetLastError=true)] static extern bool RegisterHotKey(IntPtr h,int id,int mods,int key);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr h,int id);
    readonly Window win;
    readonly Voice voice;
    readonly Forms.NotifyIcon tray = new Forms.NotifyIcon();
    readonly bool review;
    string mode, stopKey;
    bool folded, closing, hotkey, loadingReview;
    CancellationTokenSource active;
    TaskCompletionSource<bool> approval;
    T Get<T>(string name) where T:class { return (T)win.FindName(name); }
    Button Btn(string name) { return Get<Button>(name); }
    TextBox Request { get { return Get<TextBox>("Request"); } }
    ComboBox Target { get { return Get<ComboBox>("Target"); } }
    CheckBox Hands { get { return Get<CheckBox>("Hands"); } }
    void Status(string message) { Get<TextBlock>("Status").Text=message; }
    void Expand(bool open)
    {
        folded=!open;
        Get<StackPanel>("Details").Visibility=open?Visibility.Visible:Visibility.Collapsed;
        Btn("Fold").Content=open?"−":"+";
        Get<StackPanel>("Timeline").Visibility=open?Visibility.Visible:Visibility.Collapsed;
        win.Width=open?388:342;
    }
    void Refresh()
    {
        try {
            Target.ItemsSource=Desktop.Windows();
            Target.SelectedIndex=-1;
            Status(Target.Items.Count==0?"No eligible windows. Open an app and refresh.":"Choose a window to get started.");
        } catch { Status("Could not list windows. Try Refresh."); }
    }
    void Mode(string selected)
    {
        mode=selected;
        foreach(Button b in Get<UniformGridAlias>("Modes").Children) {
            bool on=(string)b.Content==mode;
            b.Background=on?(Brush)win.Resources["Surface"]:Brushes.Transparent;
            b.Foreground=(Brush)win.Resources["Ink"];
            b.FontWeight=on?FontWeights.Bold:FontWeights.Normal;
        }
        Get<TextBlock>("Hint").Text=mode=="Preview"?"See the next step without sending input.":
            mode=="Background"?"Use supported controls only. Typing replaces a field.":"Uses your mouse and keyboard. Approve each action.";
    }
    void Show()
    {
        win.Show(); win.WindowState=WindowState.Normal; Expand(true); win.Activate(); Fit();
    }
    void Cancel()
    {
        if(loadingReview && !closing) { win.Close(); return; }
        if(active!=null) active.Cancel();
        shortcutHeld=false;
        if(approval!=null) approval.TrySetResult(false);
        Hands.IsChecked=false;
        voice.Stop();
        Status("Stopped. Already dispatched input cannot be undone.");
    }
    void AudioStatus(string message)
    {
        if(voice.Listening) Label("Listening","#F85A2A");
        else if(voice.Transcribing || message=="Finishing dictation") Label("Transcribing","#EC8D15");
        else if(active==null) Label("Ready","#28A578");
        Btn("Talk").IsEnabled=!voice.Transcribing && active==null && Hands.IsChecked!=true;
        Btn("Wave").IsEnabled=!voice.Listening && !voice.Transcribing;
        Hands.IsEnabled=!voice.Transcribing && (active==null || Hands.IsChecked==true);
        if(!voice.Listening) Hands.IsChecked=false;
        if(active==null) Status(message);
    }
    void Heard(string words)
    {
        if(String.Equals(words.TrimEnd('.', '!'),"stop",StringComparison.OrdinalIgnoreCase)) { Cancel(); return; }
        if(active!=null) return;
        Request.Text=words;
        Run();
    }
    Program(bool mcp, long initialWindow)
    {
        review=mcp;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Panel.xaml"))
            win=(Window)XamlReader.Load(stream);
        win.MaxHeight=SystemParameters.WorkArea.Height-16;
        voice=new Voice(Heard,AudioStatus);
        var providers=Get<ComboBox>("Provider");
        providers.ItemsSource=new[]{"Codex CLI","LMStudio","OpenAI","Anthropic","Gemini","OpenRouter"};
        providers.SelectionChanged+=delegate {
            Get<TextBox>("Model").Text=providers.SelectedIndex==0?"default":"";
        };
        providers.SelectedIndex=0;
        foreach(Button b in Get<UniformGridAlias>("Modes").Children)
            b.Click+=delegate { Mode((string)b.Content); };
        Mode("Preview");
        BindPanel();
        Btn("Refresh").Click+=delegate { Refresh(); };
        Btn("Clear").Click+=delegate { Request.Clear(); Request.Focus(); };
        Btn("Fold").Click+=delegate { Expand(folded); };
        Btn("Run").Click+=delegate { Run(); };
        Btn("Stop").Click+=delegate { Cancel(); };
        Btn("Allow").Click+=delegate { if(approval!=null) approval.TrySetResult(true); };
        var talk=Btn("Talk");
        talk.PreviewMouseLeftButtonDown+=(s,e)=>{e.Handled=true; if(talk.CaptureMouse()) voice.Start(false);};
        talk.PreviewMouseLeftButtonUp+=(s,e)=>{e.Handled=true; talk.ReleaseMouseCapture();};
        talk.LostMouseCapture+=delegate { voice.Release(); };
        talk.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Space&&!e.IsRepeat) voice.Start(false);};
        talk.PreviewKeyUp+=(s,e)=>{if(e.Key==Key.Space) voice.Release();};
        talk.LostKeyboardFocus+=delegate {voice.Release();};
        Hands.Checked+=delegate { voice.Start(true); talk.IsEnabled=!voice.Listening; };
        Hands.Unchecked+=delegate { voice.Stop(); talk.IsEnabled=active==null; };
        win.PreviewKeyDown+=(s,e)=>{
            if(e.Key!=Key.Escape) return;
            // An idle dropdown handles Escape itself, restoring the previous selection.
            if(active==null && !loadingReview && !voice.Listening && !voice.Transcribing &&
               (providers.IsDropDownOpen || Get<ComboBox>("Target").IsDropDownOpen)) return;
            Cancel();
        };
        loadingReview=review;
        if(review) Busy(true);
        win.Loaded+=async delegate {
            var h=new WindowInteropHelper(win).Handle;
            HwndSource.FromHwnd(h).AddHook(Hook);
            int error=0;
            foreach(int key in new int[]{9,10,8,7,6,5,4,3,2,1,11}) {
                if(!RegisterHotKey(h,1,0x4003,0x6F+key)) {error=Marshal.GetLastWin32Error();continue;}
                hotkey=true;
                stopKey="Ctrl+Alt+F"+key;
                Btn("Stop").ToolTip=stopKey;
                break;
            }
            Get<TextBlock>("Keys").Text=hotkey?"Stop with "+stopKey+" or press Esc twice.":"Global shortcut unavailable. Use Stop." ;
            Refresh();
            if(initialWindow!=0) {
                Target.SelectedValue=initialWindow;
                if(Target.SelectedIndex<0) Status("Requested window unavailable. Choose a visible window.");
            }
            if(!hotkey) Status("Global stop unavailable ("+error+"). Use Stop or Esc here.");
            if(review) {
                win.Title="Parachuting • MCP review • "+stopKey;

                Status("Waiting for the MCP request…");
                var read=Task.Run(()=>ReadReview());
                if(await Task.WhenAny(read,Task.Delay(TimeSpan.FromSeconds(15)))!=read || read.IsFaulted || read.Result==null) {
                    if(!closing) win.Close();
                    return;
                }
                if(closing) return;
                Request.Text=read.Result;
                loadingReview=false;
                Busy(false);
                Status("External MCP request. Review it, select a window, then Run. Only a status is returned.");
            }
        };
        tray.Icon=System.Drawing.SystemIcons.Application;
        tray.Text="Parachuting";
        tray.DoubleClick+=delegate { Show(); };
        tray.ContextMenuStrip=new Forms.ContextMenuStrip();
        tray.ContextMenuStrip.Items.Add("Show Parachuting",null,delegate { Show(); });
        tray.ContextMenuStrip.Items.Add("Stop",null,delegate { Cancel(); });
        tray.ContextMenuStrip.Items.Add("Exit",null,delegate { win.Close(); });
        tray.Visible=true;
        win.StateChanged+=delegate { if(win.WindowState==WindowState.Minimized) {Cancel(); if(!closing) win.Hide();} };
        win.Closing+=delegate {
            closing=true; pulse.Stop(); Cancel(); voice.Dispose();
            if(shortcutRegistered) UnregisterHotKey(new WindowInteropHelper(win).Handle,2);
            if(hotkey) UnregisterHotKey(new WindowInteropHelper(win).Handle,1);
            tray.Dispose();
        };
    }
    IntPtr Hook(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled)
    {
        if(msg==0x312 && w.ToInt32()==1) {Cancel();handled=true;}
        if(msg==0x312 && w.ToInt32()==2 && shortcutRegistered) {
            handled=true;
            if(!closing && !loadingReview && active==null && !voice.Listening && !voice.Transcribing) {
                if(Target.SelectedIndex<0) {Show();Status("Choose a window before using push to talk.");}
                else { shortcutHeld=true;voice.Start(false); }
            }
        }
        return IntPtr.Zero;
    }

    public class Plan {
        public string error {get;set;}
        public string op {get;set;}
        public int x {get;set;}
        public int y {get;set;}
        public int amount {get;set;}
        public string text {get;set;}
        public override string ToString() {
            if(op=="click"||op=="scroll") return op+" at ("+x+", "+y+")"+(op=="scroll"?" • wheel "+amount:"");
            return op+"  "+text;
        }
    }
    // Console streams can block until EOF. Read on a worker and bound the UTF-8
    // payload to the MCP limit of 2,000 Unicode code points, including surrogate pairs.
    static string ReadReview()
    {
        try {
            using(var input=Console.OpenStandardInput()) {
                var bytes=new byte[8001];
                int total=0;
                while(total<bytes.Length) {
                    int count=input.Read(bytes,total,bytes.Length-total);
                    if(count==0) break;
                    total+=count;
                }
                if(total==bytes.Length) return null;
                string text=new UTF8Encoding(false,true).GetString(bytes,0,total);
                return String.IsNullOrWhiteSpace(text) || Encoding.UTF32.GetByteCount(text)>8000 || text.Contains("\0") ? null : text;
            }
        } catch(IOException) { return null; }
          catch(DecoderFallbackException) { return null; }
    }
    static async Task<Plan> Think(object data,CancellationToken token,bool codex)
    {
        if(!codex) return await RunWorker(data,token,null);
        string folder=Path.Combine(Path.GetTempPath(),"Parachuting-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try { return await RunWorker(data,token,folder); }
        finally {
            foreach(string file in new[]{"frame.jpg","schema.json","answer.json"})
                File.Delete(Path.Combine(folder,file));
            Directory.Delete(folder);
        }
    }
    static async Task<Plan> RunWorker(object data,CancellationToken token,string folder)
    {
        var json=new JavaScriptSerializer {MaxJsonLength=64000000};
        var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"runtime\python.exe");
        using(var proc=new Process()) {
            proc.StartInfo=new ProcessStartInfo(path,"-I -B -X utf8 -m freefall.windows") {
                CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8
            };
            token.ThrowIfCancellationRequested();
            if(folder!=null) proc.StartInfo.EnvironmentVariables["PARACHUTING_TURN"]=folder;
            proc.Start();
            using(token.Register(delegate {try { if(!proc.HasExited) proc.Kill(); } catch(InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {} })) {
                var output=proc.StandardOutput.ReadToEndAsync();
                var errors=proc.StandardError.ReadToEndAsync();
                // Process owns the writer. Write UTF-8 directly, then close its writer once for EOF.
                using(var input=proc.StandardInput) {
                    var bytes=Encoding.UTF8.GetBytes(json.Serialize(data));
                    token.ThrowIfCancellationRequested();
                    await input.BaseStream.WriteAsync(bytes,0,bytes.Length,token);
                }
                var result=await output;
                await errors;
                token.ThrowIfCancellationRequested();
                return json.Deserialize<Plan>(result);
            }
        }
    }
    BitmapSource Picture(string jpeg,Plan plan)
    {
        var bmp=new BitmapImage();
        using(var ms=new MemoryStream(Convert.FromBase64String(jpeg))) {
            bmp.BeginInit(); bmp.CacheOption=BitmapCacheOption.OnLoad; bmp.StreamSource=ms; bmp.EndInit();
        }
        if(plan.op!="click"&&plan.op!="scroll" && !(mode=="Background" && plan.op=="type")) return bmp;
        var v=new DrawingVisual();
        using(var g=v.RenderOpen()) {
            g.DrawImage(bmp,new Rect(0,0,bmp.PixelWidth,bmp.PixelHeight));
            var center=new Point(plan.x,plan.y);
            double radius=Math.Max(12,bmp.PixelWidth/45);
            g.DrawEllipse(null,new Pen(Brushes.White,9),center,radius,radius);
            g.DrawEllipse(null,new Pen(Brushes.Red,5),center,radius,radius);
        }
        var image=new RenderTargetBitmap(bmp.PixelWidth,bmp.PixelHeight,96,96,PixelFormats.Pbgra32);
        image.Render(v); return image;
    }
    async Task<bool> Approve(string jpeg,Plan plan,string title,CancellationToken token)
    {
        Show();
        Get<StackPanel>("Inputs").Visibility=Visibility.Collapsed;
        Label(mode=="Preview"?"Preview":"Waiting for you","#E69C0A");
        Get<Image>("Shot").Stretch=Stretch.Uniform;
        Get<Image>("Shot").MaxHeight=270;
        Get<ScrollViewer>("Zoom").HorizontalScrollBarVisibility=Get<ScrollViewer>("Zoom").VerticalScrollBarVisibility=ScrollBarVisibility.Disabled;
        Get<Image>("Shot").Source=Picture(jpeg,plan);
        Get<TextBlock>("Action").Text=mode+" • "+title+"\n"+(mode=="Background" && plan.op=="type"?"Replace entire field with\n"+plan.text:plan.ToString());
        Get<StackPanel>("Review").Visibility=Visibility.Visible;
        bool preview=mode=="Preview";
        Btn("Allow").Content=preview?"Back to request":"Approve once";
        Btn("Fold").IsEnabled=false;
        Status(preview?"Preview only. No input sent.":"Check the action and target. Stop rejects this request.");
        approval=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try {
            using(token.Register(()=>approval.TrySetResult(false))) return await approval.Task;
        } finally {
            approval=null;
            Get<StackPanel>("Review").Visibility=Visibility.Collapsed;
            Get<StackPanel>("Inputs").Visibility=Visibility.Visible;
            Btn("Fold").IsEnabled=true;
            Get<Image>("Shot").Source=null;
            Get<TextBlock>("Action").Text="";
        }
    }
    void Busy(bool value)
    {
        Btn("Settings").IsEnabled=Btn("ModelLink").IsEnabled=!value;
        Get<StackPanel>("Inputs").IsEnabled=!value;
        Btn("Run").IsEnabled=!value;
        Btn("Talk").IsEnabled=!value && Hands.IsChecked!=true;
        Hands.IsEnabled=!value || Hands.IsChecked==true;
    }
    async void Run()
    {
        if(active!=null || closing || loadingReview || voice.Transcribing) return;
        if(voice.Listening && Hands.IsChecked!=true) {Status("Release the microphone to finish speaking.");return;}
        if(String.IsNullOrWhiteSpace(Get<TextBox>("Model").Text)) {
            Expand(true);
            Get<StackPanel>("Options").Visibility=Visibility.Visible;
            Get<TextBox>("Model").Focus();
            Status("Enter the vision model name before running.");
            return;
        }
        if(Target.SelectedValue==null || String.IsNullOrWhiteSpace(Request.Text)) {
            Expand(true);Status("Select a window and enter or speak a request."); return;
        }
        long hwnd=(long)Target.SelectedValue;
        string title=((KeyValuePair<long,string>)Target.SelectedItem).Value;
        string request=Request.Text;
        var intent=System.Text.RegularExpressions.Regex.Match(request.Trim(),
            @"\A(?i:click|press)\s+(?i:the\s+)?([^.\r\n]{1,80}?)\s+(?i:button)[.!]?\z");
        string buttonName=intent.Success?intent.Groups[1].Value.Trim().Trim('"'):null;
        var providerName=Get<ComboBox>("Provider").SelectedItem.ToString();
        var provider=providerName=="Codex CLI"?"codex":providerName.ToLowerInvariant();
        string spec=provider+":"+Get<TextBox>("Model").Text.Trim();
        if(!hotkey && mode!="Preview") {Status("Global stop unavailable. Close other instances and reopen.");return;}
        active=new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var token=active.Token;
        Busy(true);
        elapsed.Restart(); lastStep=TimeSpan.Zero;
        Get<StackPanel>("Timeline").Children.Clear();
        Get<StackPanel>("Options").Visibility=Visibility.Collapsed;
        Label("Working","#F85A2A");
        var history=new List<string>();
        string receipt="Task stopped or failed.";
        try {
            bool sharing=false;
            for(int i=0;i<8;i++) {
                token.ThrowIfCancellationRequested();
                Label("Reading","#F85A2A");
                Status("Reading selected window • step "+(i+1));
                string jpeg=await Task.Run(()=>Desktop.Capture(hwnd),token);
                string controls="";
                try { controls=await Task.Run(()=>Desktop.Inspect(hwnd),token); }
                catch(System.Windows.Automation.ElementNotAvailableException) { Desktop.Validate(hwnd); }
                catch(System.Runtime.InteropServices.COMException) { Desktop.Validate(hwnd); }
                Step("Captured selected window");
                int[] point=null;
                if(buttonName!=null && history.Count==0)
                    point=await Task.Run(()=>Desktop.NamedButton(hwnd,buttonName),token);
                Plan p;
                if(point!=null) {
                    p=new Plan {op="click",x=point[0],y=point[1],text=""};
                    Step("Matched button by name");
                } else {
                    if(!sharing && provider!="lmstudio" && MessageBox.Show(win,
                        "Share screenshots of "+title+", control labels, your request and action history with "+providerName+
                        " for this task? Visible private information may be included.","Review cloud access",
                        MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) {
                        Status("Sharing declined.");return;
                    }
                    sharing=true;
                    token.ThrowIfCancellationRequested();
                    Label("Thinking","#F85A2A");
                    Status("Waiting for "+providerName+" • step "+(i+1));
                    p=await Task.Run(()=>Think(new {spec,request,mode,jpeg,controls,history},token,provider=="codex"),token);
                    token.ThrowIfCancellationRequested();
                    if(p==null || p.error!=null) { Status(p==null?"Planner exited without a response.":p.error); return; }
                    Step("Received model response");
                }
                token.ThrowIfCancellationRequested();
                if(p.op=="done") {
                    Status("Model response • "+p.text);
                    receipt="Model responded after "+history.Count+" approved actions. Check the window for results.";
                    return;
                }
                if(mode=="Preview") {
                    if(!await Approve(jpeg,p,title,token)) {Status("Preview cancelled. No input sent.");return;}
                    Status("Preview only • "+p); receipt="Preview only. No input sent."; return;
                }
                // Model inference can outlast the frame lease. A new, identical capture
                // is required before the person reviews it and again before input.
                string fresh=await Task.Run(()=>Desktop.Capture(hwnd),token);
                token.ThrowIfCancellationRequested();
                if(fresh!=jpeg) {Status("The window changed while planning. Run again for a new preview.");return;}
                if(!await Approve(jpeg,p,title,token)) {Status("Action cancelled.");return;}
                token.ThrowIfCancellationRequested();
                Label("Working","#F85A2A"); Status("Checking target before input…");
                if(mode=="Drive") win.Topmost=false;
                string result=await Task.Run(()=> {
                    Desktop.Validate(hwnd);
                    if(Desktop.Capture(hwnd)!=jpeg) throw new InvalidOperationException("Window changed. Review a fresh request.");
                    token.ThrowIfCancellationRequested();
                    if(point!=null) {
                        var again=Desktop.NamedButton(hwnd,buttonName);
                        if(again==null || again[0]!=p.x || again[1]!=p.y)
                            throw new InvalidOperationException("Button changed. Review a fresh request.");
                    }
                    return Desktop.Execute(hwnd,mode,p.op,p.x,p.y,p.text,p.amount,token);
                },token);
                win.Topmost=true;
                Step(result);
                if(point!=null) {receipt="Dispatched one approved click. Verify the result in the target.";Status(receipt);return;}
                history.Add(p+" • "+result);
                await Task.Delay(500,token);
            }
            Status("Stopped at eight approved steps. Check the target.");
            receipt="Eight steps dispatched. Outcome unverified.";
        } catch(Exception e) {
            Status(token.IsCancellationRequested?"Stopped or timed out. Check the target.":
                e is InvalidOperationException?e.Message:"Task interrupted ("+e.GetType().Name+"). Check the target and retry.");
        } finally {
            elapsed.Stop(); Label(voice.Listening?"Listening":"Ready",voice.Listening?"#F85A2A":"#28A578");
            active.Dispose(); active=null; Busy(false); if(!closing) win.Topmost=true;
            if(review && !closing) {
                Console.Out.WriteLine(receipt);Console.Out.Flush();win.Close();
            }
        }
    }
    [STAThread]
    public static void Main(string[] args)
    {
        var app=new Application();
        long initialWindow=0;
        if(args.Length==2 && args[0]=="--window") Int64.TryParse(args[1],out initialWindow);
        var ui=new Program(args.Length==1 && args[0]=="--review",initialWindow);
        if(args.Length==2 && (args[0]=="--export-panel" || args[0]=="--export-dark")) {
            ui.exportOnly=true;
            if(args[0]=="--export-dark") ui.Get<CheckBox>("Dark").IsChecked=true;
            // Render only the native idle panel. No screen pixels or open-window titles are exported.
            ui.win.ShowInTaskbar=false;
            ui.win.Left=-32000; ui.win.Top=-32000;
            ui.win.WindowStartupLocation=WindowStartupLocation.Manual;
            ui.win.ContentRendered+=delegate {
                try {
                    var view=(FrameworkElement)ui.win.Content;
                    var raster=new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth*2),(int)Math.Ceiling(view.ActualHeight*2),192,192,PixelFormats.Pbgra32);
                    raster.Render(view);
                    var png=new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(raster));
                    using(var file=new FileStream(args[1],FileMode.CreateNew)) png.Save(file);
                } finally {ui.win.Close();}
            };
        }
        app.Run(ui.win);
    }
}
