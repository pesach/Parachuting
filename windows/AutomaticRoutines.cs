using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

partial class Program
{
    CancellationTokenSource automatic;
    bool AutomaticActive { get { return automatic!=null; } }
    Func<bool> AutomaticConflict { get; set; }

    void StopAutomaticRoutines()
    {
        if(automatic!=null) automatic.Cancel();
    }

    bool AutomaticReady()
    {
        return !review && !closing && !loadingReview && !Guiding && localRequest==null &&
            mode=="Background" && hotkey && active==null && taskQueue.Count==0 && recording==null &&
            !voice.Listening && !voice.Transcribing && !Narrating && AutomaticConflict!=null && !AutomaticConflict();
    }

    static ComboBox AutomaticChoice(StackPanel host,string label,params string[] options)
    {
        host.Children.Add(new TextBlock {Text=label,Margin=new Thickness(0,6,0,2)});
        var box=new ComboBox {HorizontalAlignment=HorizontalAlignment.Stretch};
        AutomationProperties.SetName(box,label);
        foreach(string option in options) box.Items.Add(option);
        if(options.Length>0) box.SelectedIndex=0;
        host.Children.Add(box);
        return box;
    }

    TextBox AutomationNumber(StackPanel host,string label,int initial)
    {
        host.Children.Add(new TextBlock {Text=label,Margin=new Thickness(0,6,0,2)});
        var field=new TextBox {Text=initial.ToString(),Style=(Style)win.FindResource("SettingsField")};
        AutomationProperties.SetName(field,label);
        field.GotKeyboardFocus+=delegate {field.SelectAll();};
        host.Children.Add(field);
        return field;
    }

    static bool ReadAutomationNumber(TextBox field,TextBlock info,int max,out int value)
    {
        if(Int32.TryParse(field.Text.Trim(),System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture,out value) && value>0 && value<=max) return true;
        info.Text=AutomationProperties.GetName(field)+" must be a whole number from 1 to "+max+".";
        field.Focus();field.SelectAll();
        return false;
    }

    void BindAutomaticRoutines(StackPanel host)
    {
        if(review) {host.Visibility=Visibility.Collapsed;return;}
        var hint=new TextBlock {TextWrapping=TextWrapping.Wrap,
            Text="Choose a trusted window in Background mode. Stop anytime. The first limit reached ends the run."};
        host.Children.Add(hint);
        var buttons=AutomaticChoice(host,"Automatic button");
        buttons.DisplayMemberPath="Value";
        buttons.SelectedValuePath="Key";
        var timing=AutomaticChoice(host,"Run when","On appearance","Repeat at an interval");
        var repeat=new StackPanel();
        host.Children.Add(repeat);
        var interval=AutomationNumber(repeat,"Repeat every (seconds)",10);
        repeat.Visibility=Visibility.Collapsed;
        timing.SelectionChanged+=delegate {repeat.Visibility=timing.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;};
        var limit=AutomationNumber(host,"Click limit",1);
        var duration=AutomationNumber(host,"Approval duration (minutes)",15);
        var start=new Button {Content="Review automation",Margin=new Thickness(0,8,0,4)};
        host.Children.Add(start);
        var info=new TextBlock {TextWrapping=TextWrapping.Wrap};
        host.Children.Add(info);

        Action populate=delegate {
            buttons.Items.Clear();
            start.IsEnabled=false;
            if(Target.SelectedValue==null) {info.Text="Select a window first.";return;}
            try {
                long hwnd=(long)Target.SelectedValue;
                Desktop.Identity(hwnd);
                var app=Desktop.AppPath(hwnd);
                if(!Desktop.CanBindApp(app)) {info.Text="Choose a window with its own app process.";return;}
                var saved=new List<KeyValuePair<string,string>>();
                var other=new List<KeyValuePair<string,string>>();
                using(var key=Registry.CurrentUser.OpenSubKey(LibraryKey)) {
                    foreach(string label in Desktop.AutomaticLabels) {
                        var item=new LibraryEntry {App=app,Button=label};
                        LibraryEntry existing=null;
                        try {if(key!=null) existing=ReadEntry(key,EntryId(item));}
                        catch(InvalidDataException) {continue;}
                        bool known=existing!=null && SameApp(app,existing.App) &&
                            String.Equals(label,existing.Button,StringComparison.OrdinalIgnoreCase);
                        (known?saved:other).Add(new KeyValuePair<string,string>(label,known?label+" (saved)":label));
                    }
                }
                saved.AddRange(other);
                foreach(var item in saved) buttons.Items.Add(item);
                if(buttons.Items.Count>0) buttons.SelectedIndex=0;
                start.IsEnabled=buttons.SelectedIndex>=0;
                info.Text=start.IsEnabled?"Review to authorize this session only.":"No eligible buttons.";
            } catch(Exception) {info.Text="Cannot verify the app or library. Refresh the window list.";}
        };
        Target.SelectionChanged+=delegate {
            if(AutomaticActive) StopAutomaticRoutines();
            else populate();
        };
        host.IsVisibleChanged+=delegate {if(host.IsVisible && !AutomaticActive) populate();};
        populate();
        start.Click+=async delegate {
            if(AutomaticActive) {StopAutomaticRoutines();return;}
            if(!AutomaticReady()) {
                info.Text=!hotkey?"A global Stop shortcut is required. Restart Parachuting to retry.":
                    "Finish other tasks and select Background mode first.";
                return;
            }
            if(Target.SelectedValue==null || buttons.SelectedValue==null || timing.SelectedIndex<0) {
                info.Text="Choose a window, button, timing and click limit.";return;
            }
            long hwnd=(long)Target.SelectedValue;
            string label=(string)buttons.SelectedValue;
            int seconds=0,maximum,minutes;
            // .NET Framework timer delays must fit in signed 32-bit milliseconds.
            if((timing.SelectedIndex==1 && !ReadAutomationNumber(interval,info,Int32.MaxValue/1000,out seconds)) ||
               !ReadAutomationNumber(limit,info,Int32.MaxValue,out maximum) ||
               !ReadAutomationNumber(duration,info,Int32.MaxValue/60000,out minutes)) return;
            var lifetime=TimeSpan.FromMinutes(minutes);
            if(lifetime.TotalSeconds<=seconds) {
                info.Text="The first click must happen before approval expires. Increase the duration or choose a shorter interval.";
                duration.Focus();duration.SelectAll();return;
            }
            string period=minutes+(minutes==1?" minute":" minutes");
            var session=new CancellationTokenSource();
            automatic=session;
            start.Content="Stop automation";
            buttons.IsEnabled=timing.IsEnabled=interval.IsEnabled=limit.IsEnabled=duration.IsEnabled=false;
            int clicks=0;
            Desktop.AutomaticButton action=null;
            string outcome="Automation cancelled.";
            try {
                using(ClaimInput()) {
                    var token=session.Token;
                    var target=(KeyValuePair<long,string>)Target.SelectedItem;
                    var app=Desktop.AppPath(hwnd);
                    if(target.Key!=hwnd || !Desktop.CanBindApp(app) || !SafeReviewText(target.Value) ||
                        target.Value.IndexOfAny(new[]{'\r','\n','\t','\u2028','\u2029'})>=0 || target.Value.Length>180)
                        throw new InvalidOperationException();
                    action=new Desktop.AutomaticButton(hwnd,target.Value,label,lifetime);
                    info.Text="Checking the selected window…";
                    bool visible=await Task.Run(()=>action.CheckButton(false,token),token);
                    token.ThrowIfCancellationRequested();
                    if(!AutomaticReady()) return;
                    string rule=seconds==0?"Once when visible, then only after disappearing and returning.":
                        "Every "+seconds+(seconds==1?" second":" seconds")+". The first click waits one interval.";
                    if(!visible) rule="No match yet. The first matching button will be eligible.\n"+rule;
                    if(MessageBox.Show(win,"Allow unattended clicks on “"+label+"”?\n\n"+Path.GetFileName(app)+
                        "\n"+target.Value+"\n\n"+rule+"\nUp to "+maximum+(maximum==1?" click":" clicks")+" within "+period+". Stop with "+stopKey+
                        ".\n\nOnly approve a trusted app. A button name cannot prove what the app will do.",
                        "Authorize automatic clicks",MessageBoxButton.YesNo,MessageBoxImage.Warning,
                        MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                    token.ThrowIfCancellationRequested();
                    action.Start();
                    session.CancelAfter(lifetime);
                    LiveIndicator("Automatic clicks until "+DateTime.Now.Add(lifetime).ToString("T"));

                    bool armed=true;
                    while(clicks<maximum) {
                        info.Text="Active · "+clicks+" of "+maximum+" clicks · Stop with "+stopKey;
                        Status(info.Text);
                        if(seconds>0) await Task.Delay(seconds*1000,token);
                        token.ThrowIfCancellationRequested();
                        if(!AutomaticReady()) break;
                        bool present=await Task.Run(()=>action.CheckButton(armed,token),token);
                        if(!present && seconds>0) {outcome="Scheduled button unavailable. Stopped.";return;}
                        clicks=action.Sent;
                        armed=seconds>0 || !present;
                        if(seconds==0 && clicks<maximum) await Task.Delay(650,token);
                    }
                    outcome=clicks==maximum?"Click limit reached.":"Automation stopped.";
                }
            } catch(OperationCanceledException) {outcome=action!=null && action.Expired?"Approval expired.":"Automation stopped.";}
              catch(Desktop.DispatchedException) {outcome="Stopped after dispatch. Check the target before trying again.";}
              catch(Exception) {outcome="Stopped. Check the window, unique button and other running tasks.";}
            finally {
                automatic=null;
                LiveIndicator("");
                session.Dispose();
                buttons.IsEnabled=timing.IsEnabled=interval.IsEnabled=limit.IsEnabled=duration.IsEnabled=true;
                start.Content="Review automation";
                if(!closing) {
                    if(!Object.Equals(Target.SelectedValue,hwnd)) populate();
                    info.Text=outcome+" Clicks sent: "+(action==null?0:action.Sent)+".";
                    Status(info.Text);
                }
            }
        };
    }
}

public static partial class Desktop
{
    // Exact labels only. A saved routine cannot widen this list or supply commands.
    internal static readonly string[] AutomaticLabels={
        "Refresh","Reload","Zoom in","Zoom out","Next page","Previous page","Play","Pause","Zero","0"
    };

    internal sealed class AutomaticButton
    {
        readonly Stopwatch elapsed=new Stopwatch();
        readonly TimeSpan lifetime;
        internal bool Expired {get {return elapsed.Elapsed>=lifetime;}}
        internal int Sent {get;private set;}
        internal void Start() { elapsed.Start(); }

        readonly IntPtr h;
        readonly Target owner;
        readonly string title, label;
        string automationId, className;
        System.Windows.Rect location=System.Windows.Rect.Empty;
        readonly Rect frame;

        [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint access);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern bool GetUserObjectInformation(IntPtr desktop,int index,StringBuilder value,int size,out int needed);

        internal AutomaticButton(long hwnd,string title,string label,TimeSpan lifetime)
        {
            Require(Array.IndexOf(AutomaticLabels,label)>=0,"Unsupported automatic action.");
            h=new IntPtr(hwnd);
            owner=Lookup(h);
            this.title=title;
            this.label=label;
            this.lifetime=lifetime;
            using(new Pixels()) frame=Bounds(h);
        }

        void VerifyWindow()
        {
            Check(h,owner,frame);
            var text=new StringBuilder(512);
            Require(GetWindowText(h,text,text.Capacity)>0 && text.ToString()==title,"Window title changed.");
            var input=OpenInputDesktop(0,false,1);
            Require(input!=IntPtr.Zero,"Desktop unavailable.");
            try {
                int needed;
                var name=new StringBuilder(256);
                Require(GetUserObjectInformation(input,2,name,name.Capacity*2,out needed) &&
                    String.Equals(name.ToString(),"Default",StringComparison.OrdinalIgnoreCase),"Desktop switched.");
            } finally {CloseDesktop(input);}
        }

        AutomationElement FindButton(AutomationElement root,CancellationToken token)
        {
            var queue=new Queue<AutomationElement>();
            var walker=TreeWalker.ControlViewWalker;
            queue.Enqueue(root);
            int budget=640;
            AutomationElement found=null;
            while(queue.Count>0) {
                var parent=queue.Dequeue();
                for(var e=walker.GetFirstChild(parent); e!=null; e=walker.GetNextSibling(e)) {
                    token.ThrowIfCancellationRequested();
                    Require(--budget>=0,"Window too complex.");
                    var info=e.Current;
                    if(info.IsOffscreen) continue;
                    Require(!info.IsPassword && info.ControlType!=ControlType.Document &&
                        info.ControlType!=ControlType.Window,"Protected or embedded content.");
                    if(info.ControlType!=ControlType.Edit) queue.Enqueue(e);
                    if(info.ControlType!=ControlType.Button ||
                        !String.Equals(info.Name,label,StringComparison.OrdinalIgnoreCase)) continue;
                    Require(found==null,"Duplicate button.");
                    found=e;
                }
            }
            return found;
        }

        void VerifyButton(AutomationElement button,AutomationElement root)
        {
            var info=button.Current;
            var box=info.BoundingRectangle;
            Require(!info.IsPassword && info.ControlType==ControlType.Button && info.ProcessId==owner.Pid &&
                String.Equals(info.Name,label,StringComparison.OrdinalIgnoreCase) && !box.IsEmpty &&
                box.Width>0 && box.Height>0 && box.Left>=frame.Left && box.Top>=frame.Top &&
                box.Right<=frame.Right && box.Bottom<=frame.Bottom,"Button changed.");
            ValidateAction(button,root,new System.Windows.Point(box.X+box.Width/2,box.Y+box.Height/2));
            if(location.IsEmpty) {
                location=box;
                className=info.ClassName;
                automationId=info.AutomationId;
            }
            Require(box.Equals(location) && info.ClassName==className &&
                info.AutomationId==automationId,"Button replaced.");
        }

        // Absence only rearms a reflex after a complete, successful traversal.
        // A disabled, ambiguous, moved or protected control ends the session.
        internal bool CheckButton(bool invoke,CancellationToken token)
        {
            using(new Pixels()) {
                token.ThrowIfCancellationRequested();
                VerifyWindow();
                var root=AutomationElement.FromHandle(h);
                var button=FindButton(root,token);
                VerifyWindow();
                if(button==null) return false;
                VerifyButton(button,root);
                object pattern;
                Require(button.TryGetCurrentPattern(InvokePattern.Pattern,out pattern) &&
                    pattern is InvokePattern,"Button cannot be invoked.");
                if(!invoke) return true;
                Require(PasswordBounds(h,frame).Count==0,"Protected form.");
                VerifyButton(button,root);
                VerifyWindow();
                bool focused=GetForegroundWindow()==h;
                token.ThrowIfCancellationRequested();
                if(!elapsed.IsRunning || Expired)
                    throw new OperationCanceledException();
                try { ((InvokePattern)pattern).Invoke(); }
                catch(Exception) { throw new DispatchedException("Click delivery uncertain."); }
                // Focus can change after the app has handled the click. Count the
                // dispatch before checking focus so a stopped run never invites a retry.
                Sent++;
                for(int i=0;!focused && i<4;i++) {
                    Thread.Sleep(25);
                    if(GetForegroundWindow()==h) throw new DispatchedException("Window took focus.");
                }
                return true;
            }
        }
    }
}
