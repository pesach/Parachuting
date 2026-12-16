using System;
using System.Windows;
using System.Windows.Controls;

partial class Program
{
    // Only locally defined labels and counters cross the support and MCP boundaries.
    // Planner replies, window titles, typed values and exception messages stay out.
    sealed class TaskReceipt
    {
        public int Turns, Answers, Actions;
        public string Stage="Starting", Outcome="Stopped", Category="None";
        public bool Uncertain;

        public string Summary()
        {
            return Outcome+" · "+Turns+" turns · "+Answers+" answers · "+Actions+" actions sent."+
                (Uncertain?" Input may be incomplete. Check the target.":Actions>0?" Check the target for results.":"");
        }
        public string Support(string taskMode)
        {
            return "Parachuting "+CurrentVersionTag()+" · "+taskMode+"\nStage: "+Stage+" · Error: "+Category+"\n"+Summary();
        }
    }
    string supportSummary;
    void BindReceipts()
    {
        Btn("Support").Click+=delegate {
            var panel=Get<StackPanel>("SupportPanel");
            panel.Visibility=panel.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
            Get<TextBlock>("SupportText").Text=supportSummary ?? ("Parachuting "+CurrentVersionTag()+" · No completed task yet.");
        };
        Btn("CopySupport").Click+=delegate {
            try {
                Clipboard.SetText(Get<TextBlock>("SupportText").Text);
                Status("Diagnostics copied. Nothing was uploaded.");
            } catch(System.Runtime.InteropServices.ExternalException) {
                Status("Clipboard busy. Try copying again.");
            }
        };
    }
}