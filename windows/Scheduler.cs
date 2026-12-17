using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

partial class Program
{
    public class ScheduleItem
    {
        public string Id {get;set;}
        public string Request {get;set;}
        public string WindowTitle {get;set;}
        public string AppPath {get;set;}
        public int IntervalMinutes {get;set;}
        public string NextRunUtc {get;set;}
        public string LastStatus {get;set;}
    }

    readonly List<ScheduleItem> schedules = new List<ScheduleItem>();
    readonly DispatcherTimer scheduleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };

    static DateTime ComputeNextRun(DateTime nowUtc,int intervalMinutes)
    {
        int clamped=Math.Max(15,Math.Min(1440,intervalMinutes));
        return nowUtc.AddMinutes(clamped);
    }

    static int ParseIntervalMinutes(string label)
    {
        if(label=="Every 15 min") return 15;
        if(label=="Every 30 min") return 30;
        if(label=="Every 60 min") return 60;
        if(label=="Daily") return 1440;
        return 30;
    }

    void BindScheduler()
    {
        var interval=Get<ComboBox>("ScheduleInterval");
        interval.ItemsSource=new[]{"Every 15 min","Every 30 min","Every 60 min","Daily"};
        interval.SelectedIndex=1;
        Btn("AddSchedule").Click+=delegate { AddSchedule(); };
        if(review || exportOnly) return;
        LoadSchedules();
        RenderSchedules();
        scheduleTimer.Tick+=delegate { CheckSchedules(); };
        scheduleTimer.Start();
        win.Closing+=delegate { scheduleTimer.Stop(); };
    }

    void AddSchedule()
    {
        string pause=SchedulePause();
        if(pause!=null) {Status(pause);return;}
        string req=Request.Text.Trim();
        if(String.IsNullOrWhiteSpace(req) || Target.SelectedItem==null) {
            Status("Select a window and enter a request first, then click Add schedule.");
            return;
        }
        if(schedules.Count>=8) {
            Status("Maximum 8 scheduled checks reached. Remove one first.");
            return;
        }
        var selected=(KeyValuePair<long,string>)Target.SelectedItem;
        string title=selected.Value;
        int minutes=ParseIntervalMinutes((string)Get<ComboBox>("ScheduleInterval").SelectedItem);
        var item=new ScheduleItem {
            Id=Guid.NewGuid().ToString("N").Substring(0,8),
            Request=req, WindowTitle=title, IntervalMinutes=minutes,
            NextRunUtc=ComputeNextRun(DateTime.UtcNow,minutes).ToString("o"),
            LastStatus="Scheduled (Preview)"
        };
        try {
            var owner=Desktop.Identity(selected.Key);
            item.AppPath=Desktop.AppPath(selected.Key);
            if(!Desktop.CanBindApp(item.AppPath)) {Status("Shared Windows hosts cannot be scheduled.");return;}
            if(ResolveSchedule(item)!=selected.Key || !ReferenceEquals(owner,Desktop.Identity(selected.Key))) {
                Status("Window changed. Refresh and select it again.");return;
            }
        } catch(InvalidOperationException e) {Status(e.Message);return;}
        catch(Exception) {Status("Cannot verify this window. Refresh and try again.");return;}
        schedules.Add(item);
        SaveSchedules();
        RenderSchedules();
        Status("Scheduled Preview check every "+minutes+" min for "+title+".");
    }

    void LoadSchedules()
    {
        string path=Path.Combine(DataPath,"schedules.json");
        try {
            if(File.Exists(path) && new FileInfo(path).Length<1048576) {
                var items=new JavaScriptSerializer().Deserialize<ScheduleItem[]>(File.ReadAllText(path));
                if(items!=null) {
                    foreach(var s in items) {
                        if(s!=null && !String.IsNullOrWhiteSpace(s.Request) && !String.IsNullOrWhiteSpace(s.WindowTitle) && schedules.Count<8) {
                            if(String.IsNullOrEmpty(s.Id)) s.Id=Guid.NewGuid().ToString("N").Substring(0,8);
                            s.IntervalMinutes=Math.Max(15,Math.Min(1440,s.IntervalMinutes));
                            DateTime parsed;
                            if(!DateTime.TryParse(s.NextRunUtc,null,System.Globalization.DateTimeStyles.RoundtripKind,out parsed))
                                s.NextRunUtc=ComputeNextRun(DateTime.UtcNow,s.IntervalMinutes).ToString("o");
                            schedules.Add(s);
                        }
                    }
                }
            }
        } catch(Exception e) { Diagnostic("schedule-read",e.GetType().Name); }
    }

    void SaveSchedules()
    {
        if(review || exportOnly) return;
        try {
            Directory.CreateDirectory(DataPath);
            string path=Path.Combine(DataPath,"schedules.json");
            string temp=path+"."+Guid.NewGuid().ToString("N");
            File.WriteAllText(temp,new JavaScriptSerializer().Serialize(schedules));
            if(File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path);
        } catch(Exception e) { Diagnostic("schedule-write",e.GetType().Name); }
    }

    void RenderSchedules()
    {
        var list=Get<StackPanel>("ScheduleList");
        list.Children.Clear();
        foreach(var s in schedules) {
            var item=s;
            var card=new Border {
                CornerRadius=new CornerRadius(7), Padding=new Thickness(7,5,7,5),
                Margin=new Thickness(0,2,0,2)
            };
            card.SetResourceReference(Border.BackgroundProperty,"Tile");
            var stack=new StackPanel();
            var top=new DockPanel();
            var del=new Button {Content="×",FontSize=11,Padding=new Thickness(5,1,5,1),Margin=new Thickness(4,0,0,0),ToolTip="Delete schedule"};
            DockPanel.SetDock(del,Dock.Right);
            del.Click+=delegate { schedules.Remove(item); SaveSchedules(); RenderSchedules(); };
            top.Children.Add(del);
            var runNow=new Button {Content="Run now",FontSize=11,Padding=new Thickness(5,1,5,1),ToolTip="Run this Preview check now"};
            runNow.SetResourceReference(Button.BackgroundProperty,"Surface");
            DockPanel.SetDock(runNow,Dock.Right);
            bool bound=Desktop.CanBindApp(item.AppPath);
            runNow.IsEnabled=bound;
            runNow.Click+=delegate { TriggerSchedule(item); };
            top.Children.Add(runNow);
            top.Children.Add(new TextBlock {
                Text=item.Request, FontSize=12, FontWeight=FontWeights.SemiBold,
                TextTrimming=TextTrimming.CharacterEllipsis, VerticalAlignment=VerticalAlignment.Center
            });
            stack.Children.Add(top);
            DateTime next;
            string nextText=DateTime.TryParse(item.NextRunUtc,null,System.Globalization.DateTimeStyles.RoundtripKind,out next)
                ? next.ToLocalTime().ToString("HH:mm") : "—";
            var sub=new TextBlock {
                Text=item.WindowTitle+(bound?" · next "+nextText:""),
                ToolTip=item.WindowTitle, FontSize=11, TextTrimming=TextTrimming.CharacterEllipsis
            };
            sub.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            stack.Children.Add(sub);
            var detail=new TextBlock {
                Text=bound?(item.LastStatus ?? "Idle"):
                    String.IsNullOrWhiteSpace(item.AppPath)?"Paused. Select the original window, remove this old schedule and add it again.":"Paused. Shared Windows hosts cannot be scheduled.",
                FontSize=11, TextWrapping=TextWrapping.Wrap
            };
            detail.SetResourceReference(TextBlock.ForegroundProperty,bound?"Muted":"Danger");
            stack.Children.Add(detail);
            card.Child=stack;
            list.Children.Add(card);
        }
    }

    // Timer and Run now must agree. Defer instead of queuing a stale window.
    string SchedulePause()
    {
        if(closing || review || exportOnly || Guiding || loadingReview || localRequest!=null)
            return "Paused during setup or external review.";
        if(AreaOnly || Walkthrough) return "Paused. Turn off area selection and walkthrough in Preview.";
        if(recording!=null || voice.Transcribing || voice.Listening || Narrating)
            return "Paused while recording, listening or speaking.";
        if(LiveBusy || active!=null || taskQueue.Count!=0) return "Paused until the current tasks finish.";
        return null;
    }

    // Never silently bind a title-only legacy schedule to whichever app opens first.
    static long ResolveSchedule(ScheduleItem item)
    {
        if(String.IsNullOrWhiteSpace(item.AppPath))
            throw new InvalidOperationException("Remove this old schedule and add it again.");
        // Desktop.Windows uses a 512-character buffer including the terminator.
        if(item.WindowTitle.Length>=511)
            throw new InvalidOperationException("This window title is too long to match safely.");
        long match=0;
        foreach(var pair in Desktop.Windows()) {
            if(!String.Equals(pair.Value,item.WindowTitle,StringComparison.Ordinal)) continue;
            if(!SameApp(Desktop.AppPath(pair.Key),item.AppPath)) continue;
            if(match!=0) throw new InvalidOperationException("Multiple matching windows. Close duplicates and retry.");
            match=pair.Key;
        }
        if(match==0) throw new InvalidOperationException("Open the original app with the exact scheduled title.");
        Desktop.Identity(match);
        return match;
    }

    void ValidateScheduledTarget(string scheduleId,long hwnd)
    {
        var item=schedules.Find(s=>s.Id==scheduleId);
        if(item==null || ResolveSchedule(item)!=hwnd)
            throw new InvalidOperationException("Scheduled window changed. Review the schedule.");
    }

    void CheckSchedules()
    {
        if(closing || review || exportOnly) return;
        var now=DateTime.UtcNow;
        foreach(var item in schedules) {
            if(!Desktop.CanBindApp(item.AppPath)) continue;
            DateTime due;
            if(!DateTime.TryParse(item.NextRunUtc,null,System.Globalization.DateTimeStyles.RoundtripKind,out due)) continue;
            if(due<=now) {
                TriggerSchedule(item,true);
                break;
            }
        }
    }

    void TriggerSchedule(ScheduleItem item,bool automatic=false)
    {
        string pause=SchedulePause();
        if(pause!=null) {
            if(!automatic) Status(pause);
            if(item.LastStatus!=pause) {item.LastStatus=pause;RenderSchedules();}
            return;
        }
        if(automatic) {
            item.NextRunUtc=ComputeNextRun(DateTime.UtcNow,item.IntervalMinutes).ToString("o");
            SaveSchedules();
        }
        long hwnd;
        try {hwnd=ResolveSchedule(item);}
        catch(InvalidOperationException e) {MarkScheduleFinished(item.Id,e.Message);return;}
        catch(Exception) {MarkScheduleFinished(item.Id,"Cannot verify this window. Refresh and try again.");return;}
        ExecuteTask(hwnd,item.WindowTitle,"Preview",item.Request,item.Id);
    }

    void MarkScheduleFinished(string scheduleId,string status)
    {
        foreach(var s in schedules) {
            if(s.Id==scheduleId) {
                s.LastStatus=DateTime.Now.ToString("HH:mm")+" · "+(status ?? "Done");
                SaveSchedules();
                RenderSchedules();
                break;
            }
        }
    }
}
