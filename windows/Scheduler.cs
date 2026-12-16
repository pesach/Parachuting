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
        if(review) return;
        if(mode=="Preview" && (AreaOnly || Walkthrough)) {
            Status("Area questions and walkthroughs require a person. Turn them off to schedule a regular Preview.");return;
        }
        string req=Request.Text.Trim();
        if(String.IsNullOrWhiteSpace(req) || Target.SelectedItem==null) {
            Status("Select a window and enter a request first, then click Add schedule.");
            return;
        }
        if(schedules.Count>=8) {
            Status("Maximum 8 scheduled checks reached. Remove one first.");
            return;
        }
        string title=((KeyValuePair<long,string>)Target.SelectedItem).Value;
        int minutes=ParseIntervalMinutes((string)Get<ComboBox>("ScheduleInterval").SelectedItem);
        var item=new ScheduleItem {
            Id=Guid.NewGuid().ToString("N").Substring(0,8),
            Request=req, WindowTitle=title, IntervalMinutes=minutes,
            NextRunUtc=ComputeNextRun(DateTime.UtcNow,minutes).ToString("o"),
            LastStatus="Scheduled (Preview)"
        };
        schedules.Add(item);
        SaveSchedules();
        RenderSchedules();
        Status("Scheduled Preview check every "+minutes+" min for "+title+".");
    }

    void LoadSchedules()
    {
        string path=Path.Combine(DataPath,"schedules.json");
        try {
            if(File.Exists(path) && new FileInfo(path).Length<32768) {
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
                Text=item.WindowTitle+" · next "+nextText+" · "+(item.LastStatus ?? "Idle"),
                FontSize=11, TextTrimming=TextTrimming.CharacterEllipsis
            };
            sub.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            stack.Children.Add(sub);
            card.Child=stack;
            list.Children.Add(card);
        }
    }

    void CheckSchedules()
    {
        if(closing || review || Guiding || loadingReview || recording!=null || voice.Transcribing || (mode=="Preview" && (AreaOnly || Walkthrough))) return;
        var now=DateTime.UtcNow;
        foreach(var item in new List<ScheduleItem>(schedules)) {
            DateTime due;
            if(!DateTime.TryParse(item.NextRunUtc,null,System.Globalization.DateTimeStyles.RoundtripKind,out due)) continue;
            if(due<=now) {
                item.NextRunUtc=ComputeNextRun(now,item.IntervalMinutes).ToString("o");
                SaveSchedules();
                TriggerSchedule(item);
                break;
            }
        }
    }

    void TriggerSchedule(ScheduleItem item)
    {
        if(closing || review || Guiding) return;
        Dictionary<long,string> open;
        try { open=Desktop.Windows(); }
        catch(Exception) { item.LastStatus="Could not list windows"; RenderSchedules(); return; }
        long matchHwnd=0;
        string matchTitle=null;
        foreach(var kv in open) {
            if(String.Equals(kv.Value,item.WindowTitle,StringComparison.OrdinalIgnoreCase)) {
                matchHwnd=kv.Key; matchTitle=kv.Value; break;
            }
            if(matchHwnd==0 && kv.Value.IndexOf(item.WindowTitle,StringComparison.OrdinalIgnoreCase)>=0) {
                matchHwnd=kv.Key; matchTitle=kv.Value;
            }
        }
        if(matchHwnd==0) {
            item.LastStatus="Window not open at "+DateTime.Now.ToString("HH:mm");
            SaveSchedules();
            RenderSchedules();
            return;
        }
        // Strictly enforce Preview mode for scheduled checks (never clicks or types unattended).
        if(active!=null) {
            EnqueueTask(matchHwnd,matchTitle,"Preview",item.Request,item.Id);
        } else {
            ExecuteTask(matchHwnd,matchTitle,"Preview",item.Request,item.Id);
        }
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
