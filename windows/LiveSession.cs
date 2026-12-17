using Microsoft.Win32;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

partial class Program
{
    CancellationTokenSource mediaRequest;
    bool LiveBusy { get { return MediaActive || AutomaticActive || mediaRequest!=null; } }
    bool SharingStream { get { return analysis!=null; } }
    TextBlock MediaAnswer { get { return Get<TextBlock>("MediaAnswer"); } }

    void LiveIndicator(string text)
    {
        var label=Get<TextBlock>("LiveStatus");
        label.Text=text;
        label.Visibility=text.Length==0?Visibility.Collapsed:Visibility.Visible;
        if(!closing) tray.Text=text.Length==0?"Parachuting":"Parachuting • "+text;
    }

    void BindLiveTools()
    {
        if(review) { Get<Border>("LiveCard").Visibility=Visibility.Collapsed; return; }
        MediaConflict=()=>AutomaticActive || SpokenBusy || mediaRequest!=null;
        AutomaticConflict=()=>MediaActive || SpokenBusy || mediaRequest!=null;
        BindLiveMedia(Get<StackPanel>("MediaHost"));
        BindSpokenControl(Get<StackPanel>("SpokenHost"),()=>LiveBusy);
        BindAutomaticRoutines(Get<StackPanel>("AutoHost"));
        Btn("AnalyzeStream").Click+=delegate { ToggleAnalysis(); };
        Get<ComboBox>("Provider").SelectionChanged+=delegate { EndStreamAnalysis(); };
        Get<TextBox>("Model").TextChanged+=delegate { EndStreamAnalysis(); };
        Get<TextBox>("Endpoint").TextChanged+=delegate { EndStreamAnalysis(); };
        Get<CheckBox>("Remote").Checked+=delegate { EndStreamAnalysis(); };
        Get<CheckBox>("Remote").Unchecked+=delegate { EndStreamAnalysis(); };
        SystemEvents.SessionSwitch+=SessionChanged;
        SystemEvents.PowerModeChanged+=PowerChanged;
        win.Closed+=delegate {
            SystemEvents.SessionSwitch-=SessionChanged;
            SystemEvents.PowerModeChanged-=PowerChanged;
        };
    }
    void SessionChanged(object sender,SessionSwitchEventArgs e)
    {
        if(e.Reason==SessionSwitchReason.SessionLock || e.Reason==SessionSwitchReason.ConsoleDisconnect ||
           e.Reason==SessionSwitchReason.RemoteDisconnect || e.Reason==SessionSwitchReason.SessionLogoff)
            StopOnInterruption();
    }
    void PowerChanged(object sender,PowerModeChangedEventArgs e)
    {
        if(e.Mode==PowerModes.Suspend) StopOnInterruption();
    }
    void StopOnInterruption()
    {
        win.Dispatcher.BeginInvoke(DispatcherPriority.Send,new Action(delegate {
            if(!closing && (LiveBusy || SpokenBusy || approval!=null || voice.Listening || voice.Transcribing || recording!=null)) Cancel();
        }));
    }
    void StopLiveTools()
    {
        if(review) return;
        StopSpokenControl();
        StopAutomaticRoutines();
        EndStreamAnalysis();
        StopLiveMedia();
        MediaAnswer.Text="";
    }

    string MediaDestination(out string spec,out string endpoint)
    {
        string provider=VendorId((string)Get<ComboBox>("Provider").SelectedItem);
        string model=Get<TextBox>("Model").Text.Trim();
        spec=provider+":"+model;
        endpoint=IsLocalProvider(provider)?Server():"";
        if(!ValidModel(model)) {Status("Choose a vision model first.");return null;}
        return endpoint==null?null:spec+(endpoint.Length==0?"":" at "+endpoint);
    }

    // Media has no route to the task executor, even if the provider returns an action.
    async Task<string> DescribeFrame(string spec,string endpoint,string jpeg,string question,CancellationToken token)
    {
        string provider=spec.Split(':')[0];
        var planner=new Planner();
        try {
            var plan=await Task.Run(()=>planner.Think(new {spec,endpoint,request=question,mode="Preview",
                jpeg,controls="",history=new string[0],area=true,walkthrough=false},token,provider=="codex",provider),token);
            token.ThrowIfCancellationRequested();
            if(plan==null || plan.error!=null || plan.op!="done" || String.IsNullOrWhiteSpace(plan.text))
                throw new InvalidOperationException();
            return plan.text;
        } finally { Cleanup(planner); }
    }

    async Task AskMedia(string jpeg,string question)
    {
        string spec,endpoint;
        if(review || active!=null || closing || AutomaticActive || SpokenBusy || SharingStream) return;
        string destination=MediaDestination(out spec,out endpoint);
        if(destination==null) return;
        MediaAnswer.Text="";
        active=mediaRequest=new CancellationTokenSource();
        var token=active.Token;
        Busy(true);
        try {
            var prompt=new Plan {op="ask",text="Send this "+MediaSnapshotSource+" image and question to "+destination+"?\n"+question,
                choices=new[]{"Cancel","Send once"}};
            string pick=await AskChoice(jpeg,prompt,"Review snapshot",token);
            token.ThrowIfCancellationRequested();
            if(pick!="Send once" || !MediaSnapshotValid()) {Status("Snapshot discarded.");return;}
            Status("Waiting for an answer…");
            string answer=await DescribeFrame(spec,endpoint,jpeg,question,token);
            token.ThrowIfCancellationRequested();
            MediaAnswer.Text=answer;
            Status("Snapshot answer ready in Live tools.");
            MediaAnswer.BringIntoView();
        } catch(OperationCanceledException) { Status("Snapshot request stopped."); }
          catch(Exception) { Status("No snapshot answer. Check your vision provider and connection."); }
        finally {
            mediaRequest.Dispose(); active=mediaRequest=null;
            Busy(false); Label("Ready","#28A578");
        }
    }

    sealed class AnalysisSession
    {
        public string Spec,Endpoint,Previous;
        public DateTime Next;
        public bool Pending;
        public readonly CancellationTokenSource Stop=new CancellationTokenSource();
        public readonly DispatcherTimer Expiry=new DispatcherTimer {Interval=TimeSpan.FromMinutes(15)};
    }
    AnalysisSession analysis;
    void ToggleAnalysis()
    {
        if(SharingStream) { EndStreamAnalysis();return; }
        if(!ScreenStreaming) {Status("Start a window stream first.");return;}
        string spec,endpoint;
        string destination=MediaDestination(out spec,out endpoint);
        if(destination==null) return;
        if(MessageBox.Show(win,"Send changed frames of the selected window to "+destination+
            " for a description every 10 seconds at most? This includes private content that appears later, even while minimized. Charges may apply. Sharing ends after 15 minutes or when you stop.",
            "Share window changes?",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes ||
            closing || !ScreenStreaming) return;
        var session=analysis=new AnalysisSession { Spec=spec,Endpoint=endpoint };
        session.Expiry.Tick+=delegate {if(analysis==session) EndStreamAnalysis();};
        session.Expiry.Start();
        Btn("AnalyzeStream").Content="Stop sharing changes";
        MediaAnswer.Text="Waiting for the next frame…";
        RefreshStreamIndicator();
    }
    void EndStreamAnalysis()
    {
        var session=analysis;
        if(session==null) return;
        analysis=null;
        session.Expiry.Stop();
        session.Stop.Cancel();
        if(!session.Pending) session.Stop.Dispose();
        session.Previous=null;
        MediaAnswer.Text="";
        Btn("AnalyzeStream").Content="Analyze window changes…";
        if(!closing) RefreshStreamIndicator();
    }
    async void OnStreamFrame(string jpeg)
    {
        var session=analysis;
        if(session==null || session.Pending || DateTime.UtcNow<session.Next) return;
        session.Pending=true;
        session.Next=DateTime.UtcNow.AddSeconds(10);
        var token=session.Stop.Token;
        try {
            string previous=session.Previous;
            if(previous!=null && await Task.Run(()=>Desktop.VisiblySame(previous,jpeg,0,0,false),token)) return;
            token.ThrowIfCancellationRequested();
            session.Previous=jpeg;
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                timeout.CancelAfter(TimeSpan.FromSeconds(90));
                string answer=await DescribeFrame(session.Spec,session.Endpoint,jpeg,"Briefly describe the current visible state of this window.",timeout.Token);
                if(analysis==session) MediaAnswer.Text=answer;
            }
        } catch(Exception) {
            if(analysis==session) {EndStreamAnalysis();Status("Sharing stopped. Check your vision provider and connection.");}
        } finally {
            session.Pending=false;
            if(analysis!=session) session.Stop.Dispose();
        }
    }
}