using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

partial class Program
{
    sealed class TaskRecord
    {
        public DateTime Time;
        public string Request, Title, Mode, Summary;
        public int Steps;
        public long Hwnd;
    }

    readonly List<TaskRecord> taskHistory = new List<TaskRecord>();

    void BindHistory()
    {
        Btn("HistoryBtn").Click+=delegate {
            var panel=Get<Border>("HistoryPanel");
            panel.Visibility=panel.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
            if(panel.Visibility==Visibility.Visible) RenderHistory();
        };
        Btn("ClearHistory").Click+=delegate {
            taskHistory.Clear();
            RenderHistory();
        };
    }

    void RecordHistory(string request,string title,string taskMode,string summary,int steps,long hwnd)
    {
        if(String.IsNullOrWhiteSpace(request)) return;
        taskHistory.Insert(0,new TaskRecord {
            Time=DateTime.Now, Request=request.Trim(), Title=title ?? "",
            Mode=taskMode ?? "Preview", Summary=(summary ?? "").Trim(),
            Steps=steps, Hwnd=hwnd
        });
        if(taskHistory.Count>20) taskHistory.RemoveRange(20,taskHistory.Count-20);
        if(Get<Border>("HistoryPanel").Visibility==Visibility.Visible) RenderHistory();
    }

    void RenderHistory()
    {
        var list=Get<StackPanel>("HistoryList");
        list.Children.Clear();
        Get<TextBlock>("HistoryEmpty").Visibility=taskHistory.Count==0?Visibility.Visible:Visibility.Collapsed;
        foreach(var rec in taskHistory) {
            var item=rec;
            var card=new Border {
                CornerRadius=new CornerRadius(7), Padding=new Thickness(7,5,7,5),
                Margin=new Thickness(0,3,0,3)
            };
            card.SetResourceReference(Border.BackgroundProperty,"Surface");
            var stack=new StackPanel();
            var top=new DockPanel();
            var rerun=new Button {Content="Reuse",FontSize=11,Padding=new Thickness(6,2,6,2),ToolTip="Load this request into the input box"};
            rerun.SetResourceReference(Button.BackgroundProperty,"Tile");
            DockPanel.SetDock(rerun,Dock.Right);
            rerun.Click+=delegate {
                Request.Text=item.Request;
                if(!review) Mode(item.Mode);
                Refresh();
                if(Target.ItemsSource!=null) Target.SelectedValue=item.Hwnd;
                Get<Border>("HistoryPanel").Visibility=Visibility.Collapsed;
                Request.Focus();
            };
            top.Children.Add(rerun);
            var meta=new TextBlock {
                Text=item.Time.ToString("HH:mm")+" · "+item.Mode+" · "+item.Title,
                FontSize=11, TextTrimming=TextTrimming.CharacterEllipsis, VerticalAlignment=VerticalAlignment.Center
            };
            meta.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            top.Children.Add(meta);
            stack.Children.Add(top);
            stack.Children.Add(new TextBlock {
                Text=item.Request, FontSize=12, FontWeight=FontWeights.SemiBold,
                TextTrimming=TextTrimming.CharacterEllipsis, Margin=new Thickness(0,2,0,1)
            });
            if(!String.IsNullOrEmpty(item.Summary)) {
                var sum=new TextBlock {
                    Text=item.Summary, FontSize=11, TextWrapping=TextWrapping.Wrap, MaxHeight=42,
                    TextTrimming=TextTrimming.CharacterEllipsis
                };
                sum.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
                stack.Children.Add(sum);
            }
            card.Child=stack;
            list.Children.Add(card);
        }
    }
}
