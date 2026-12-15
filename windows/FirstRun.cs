using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

partial class Program
{
    bool Guiding { get {return Get<StackPanel>("Welcome").Visibility==Visibility.Visible;} }
    ComboBox ExplorerList { get {return Get<ComboBox>("TourWindow");} }
    string suggested, localRequest, priorRequest, priorMode;
    long localWindow;

    static string Preset(string provider)
    {
        switch(provider) {
            case "OpenAI": return "gpt-4.1-mini";
            case "Gemini": return "gemini-3.6-flash";
            case "Anthropic": return "claude-sonnet-5-5";
            case "Codex CLI": return "default";
            default: return "";
        }
    }

    void BindGuide()
    {
        Btn("SetupHelp").Click+=delegate { Guide(true); };
        Btn("TourRefresh").Click+=delegate { ListApps(); };
        ExplorerList.SelectionChanged+=delegate { ClearButtons(); };
        Btn("TourRead").Click+=delegate { FindButtons(); };
        Btn("ShowProviders").Click+=delegate {
            var guide=Get<StackPanel>("Guide");
            guide.Visibility=guide.IsVisible?Visibility.Collapsed:Visibility.Visible;
            if(guide.IsVisible) {guide.UpdateLayout();guide.BringIntoView();}
        };
        Btn("ChooseOpenAI").Click+=delegate { Suggest("OpenAI"); };
        Btn("ChooseClaude").Click+=delegate { Suggest("Anthropic"); };
        Btn("ChooseGemini").Click+=delegate { Suggest("Gemini"); };
        Btn("UseProvider").Click+=delegate {
            Get<ComboBox>("Provider").SelectedItem=suggested;
            Get<TextBox>("Model").Text=Preset(suggested);
            Mode("Preview");
            Guide(false);
            Status("Model selected. Restart the app if you just added your key in Windows.");
        };
        Btn("SkipSetup").Click+=delegate { Guide(false); };
    }

    void Suggest(string name)
    {
        suggested=name;
        string label=name=="Anthropic"?"Claude":name;
        foreach(string choice in new[]{"OpenAI","Claude","Gemini"}) {
            Button option=Btn("Choose"+choice);
            option.Background=choice==label?(Brush)win.Resources["Tile"]:Brushes.Transparent;
            option.FontWeight=choice==label?FontWeights.Bold:FontWeights.Normal;
        }
        Get<TextBox>("ProviderSite").Text=name=="Anthropic"?"https://platform.claude.com/keys/api-keys":
            name=="OpenAI"?"https://platform.openai.com/api-keys":"https://aistudio.google.com/apikey";
        Get<TextBox>("ProviderVariable").Text=name.ToUpperInvariant()+"_API_KEY";
        Btn("UseProvider").Content="Use "+label+" in Preview";
    }

    void Guide(bool open)
    {
        if(review || active!=null || recording!=null || voice.Transcribing || voice.Listening) return;
        Expand(true);
        ClearButtons();
        Get<StackPanel>("Options").Visibility=Visibility.Collapsed;
        Get<StackPanel>("Guide").Visibility=Visibility.Collapsed;
        Get<StackPanel>("Workspace").Visibility=open?Visibility.Collapsed:Visibility.Visible;
        Get<StackPanel>("Welcome").Visibility=open?Visibility.Visible:Visibility.Collapsed;
        Get<Border>("StatusBar").Visibility=open?Visibility.Collapsed:Visibility.Visible;
        Btn("Fold").Visibility=open?Visibility.Collapsed:Visibility.Visible;
        if(open) {
            string current=(string)Get<ComboBox>("Provider").SelectedItem;
            Suggest(current=="Anthropic" || current=="Gemini"?current:"OpenAI");
            ListApps();
        } else {
            if(localRequest==null) {
                preferencesChanged=true;
                SavePreferences();
            }
            Status("Choose a window, then type a request or hold the microphone.");
        }
    }

    void ListApps()
    {
        Refresh();
        ExplorerList.ItemsSource=Target.ItemsSource;
        ExplorerList.SelectedIndex=-1;
        ClearButtons();
        if(ExplorerList.Items.Count==0) Get<TextBlock>("TourResult").Text="No open windows found. Open Calculator and refresh.";
    }
    void ClearButtons()
    {
        Get<TextBlock>("TourPlaceholder").Visibility=ExplorerList.SelectedIndex<0?Visibility.Visible:Visibility.Collapsed;
        Get<StackPanel>("TourButtons").Children.Clear();
        Get<TextBlock>("TourResult").Text="";
    }
    async void FindButtons()
    {
        var result=Get<TextBlock>("TourResult");
        if(ExplorerList.SelectedIndex<0) {result.Text="Choose a window first.";return;}
        long handle=((KeyValuePair<long,string>)ExplorerList.SelectedItem).Key;
        ClearButtons();
        result.Text="Looking for buttons on this PC…";
        ExplorerList.IsEnabled=Btn("TourRefresh").IsEnabled=Btn("TourRead").IsEnabled=false;
        try {
            var labels=await Task.Run(()=>Desktop.Inspect(handle,true));
            if(!Guiding || closing || ExplorerList.SelectedIndex<0) return;
            var buttons=Get<StackPanel>("TourButtons");
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string row in labels.Split('\n')) {
                int marker=row.IndexOf(") ",StringComparison.Ordinal);
                if(marker<0) continue;
                var name=row.Substring(marker+2).Trim();
                if(name.Length==0 || name.Length>80 || name.Contains(".") || name.Contains("\"") || !seen.Add(name)) continue;
                if(name=="Close" || name=="Minimize" || name=="Maximize" || name=="Restore") continue;
                var button=new Button {Content=new TextBlock {Text=name,TextTrimming=TextTrimming.CharacterEllipsis},Margin=new Thickness(0,2,0,2)};
                button.SetResourceReference(Button.BackgroundProperty,"Tile");
                button.Click+=delegate {
                    priorRequest=Request.Text;
                    priorMode=mode;
                    localWindow=handle;
                    localRequest="Click the "+name+" button.";
                    Mode("Preview");
                    Guide(false);
                    Target.SelectedValue=handle;
                    Request.Text=localRequest;
                    Run();
                };
                buttons.Children.Add(button);
                if(buttons.Children.Count==5) break;
            }
            result.Text=buttons.Children.Count==0?"No named buttons found. Try Calculator.":"Choose a button to see it marked on a local screenshot.";
        } catch(Exception) { result.Text="Could not read that window. Try Refresh or choose a different app."; }
        finally {ExplorerList.IsEnabled=Btn("TourRefresh").IsEnabled=Btn("TourRead").IsEnabled=true;}
    }
}
