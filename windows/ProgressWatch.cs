using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

partial class Program
{
    sealed class ProgressTarget
    {
        public long Window;
        public object Owner;
        public AutomationElement Bar;
        public string Label;
        public override string ToString() {return Label;}

        public double Read()
        {
            // A recycled handle or a replacement progress bar must never inherit a watch.
            if(!ReferenceEquals(Owner,Desktop.Identity(Window)) || Desktop.IsExcluded(Window))
                throw new InvalidOperationException();
            var root=AutomationElement.FromHandle(new IntPtr(Window));
            var node=Bar;
            int depth=0;
            while(node!=null && !Automation.Compare(node,root) && depth++<64)
            {
                if(node.Current.IsPassword) throw new InvalidOperationException();
                node=TreeWalker.RawViewWalker.GetParent(node);
            }
            if(node==null || !Automation.Compare(node,root) || Bar.Current.IsPassword ||
               Bar.Current.ControlType!=ControlType.ProgressBar) throw new InvalidOperationException();
            var range=((RangeValuePattern)Bar.GetCurrentPattern(RangeValuePattern.Pattern)).Current;
            double low=range.Minimum, high=range.Maximum, value=range.Value;
            if(!(high>low && value>=low && value<=high)) throw new InvalidOperationException();
            return (value-low)/(high-low);
        }
    }
    readonly DispatcherTimer progressTimer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(3) };
    ProgressTarget watched;
    DateTime watchEnd;
    bool polling;
    int watchGeneration;

    static List<ProgressTarget> FindProgressBars(long hwnd)
    {
        var list=new List<ProgressTarget>();
        object owner=Desktop.Identity(hwnd);
        if(Desktop.IsExcluded(hwnd)) throw new InvalidOperationException();
        var root=AutomationElement.FromHandle(new IntPtr(hwnd));
        var bars=root.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ProgressBar));
        foreach(AutomationElement bar in bars) {
            try {
                var item=new ProgressTarget {Window=hwnd,Owner=owner,Bar=bar};
                double fraction=item.Read();
                if(!(fraction>=0 && fraction<1)) continue;
                string name=bar.Current.Name ?? "";
                item.Label=(list.Count+1)+" · "+Math.Floor(fraction*100)+"% "+name;
                list.Add(item);
                if(list.Count==32) break;
            } catch(InvalidOperationException) {} catch(ElementNotAvailableException) {}
        }
        return list;
    }

    void BindProgress()
    {
        var pick=Get<ComboBox>("ProgressChoices");
        var info=Get<TextBlock>("WatchInfo");
        var button=Btn("FindProgress");
        button.Click+=async delegate {
            if(watched!=null) {StopWatch("Watch stopped.");return;}
            if(Target.SelectedValue==null) {info.Text="Select a window first.";return;}
            long hwnd=(long)Target.SelectedValue;
            int gen=++watchGeneration;
            button.IsEnabled=false;
            pick.ItemsSource=null;
            Get<DockPanel>("ProgressPicker").Visibility=Visibility.Collapsed;
            info.Text="Looking for accessible progress bars…";
            try {
                var read=Task.Run(()=>FindProgressBars(hwnd));
                if(await Task.WhenAny(read,Task.Delay(8000))!=read) throw new TimeoutException();
                var list=await read;
                if(closing || gen!=watchGeneration) return;
                if(list.Count==0) {info.Text="No active progress bar with a readable value found.";return;}
                pick.ItemsSource=list;
                pick.SelectedIndex=0;
                Get<DockPanel>("ProgressPicker").Visibility=Visibility.Visible;
                info.Text="Choose a bar to watch for up to 30 minutes.";
            } catch(Exception) {
                if(gen==watchGeneration) info.Text="Window unavailable or excluded. Refresh the window list.";
            } finally {if(gen==watchGeneration) button.IsEnabled=true;}
        };
        Target.SelectionChanged+=delegate {
            if(watched==null) StopWatch("");
        };
        Btn("StartWatch").Click+=delegate {
            var item=pick.SelectedItem as ProgressTarget;
            if(item==null || !object.Equals(Target.SelectedValue,item.Window)) return;
            watched=item;
            watchEnd=DateTime.UtcNow.AddMinutes(30);
            button.Content="Stop watching";
            Get<DockPanel>("ProgressPicker").Visibility=Visibility.Collapsed;
            info.Text="Watching until "+watchEnd.ToLocalTime().ToString("t");
            progressTimer.Start();
            PollProgress();
        };
        progressTimer.Tick+=delegate { PollProgress(); };
    }
    void StopWatch(string message)
    {
        watchGeneration++;
        watched=null;
        progressTimer.Stop();
        Btn("FindProgress").Content="Find progress bars in selected window";
        Btn("FindProgress").IsEnabled=true;
        Get<DockPanel>("ProgressPicker").Visibility=Visibility.Collapsed;
        Get<ComboBox>("ProgressChoices").ItemsSource=null;
        Get<TextBlock>("WatchInfo").Text=message;
    }
    void EndWatch(string message)
    {
        StopWatch(message);
        if(!closing && !win.IsVisible) Notify("Parachuting",message);
    }
    async void PollProgress()
    {
        if(watched==null || closing) return;
        if(DateTime.UtcNow>=watchEnd) {EndWatch("Watch expired after 30 minutes.");return;}
        if(polling) return;
        polling=true;
        var item=watched;
        try {
            var read=Task.Run(()=>item.Read());
            if(await Task.WhenAny(read,Task.Delay(8000))!=read) throw new TimeoutException();
            double value=await read;
            if(closing || item!=watched) return;
            if(DateTime.UtcNow>=watchEnd) {EndWatch("Watch expired.");return;}
            if(value>=1) {
                StopWatch("Progress reached 100%.");
                Notify("Parachuting","The watched progress bar reached 100%.");
            } else Get<TextBlock>("WatchInfo").Text=Math.Floor(value*100)+"% · Watching until "+watchEnd.ToLocalTime().ToString("t");
        } catch(Exception) {
            if(item==watched) EndWatch("Watch ended. Window or progress bar unavailable.");
        } finally {polling=false;}
    }
}