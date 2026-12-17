using System;
using System.Collections.Generic;
using System.Diagnostics;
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
        Btn("OpenProviderSite").Click+=delegate {
            string url=ProviderUrl(suggested);
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute=true }); }
            catch(Exception) { Get<TextBlock>("GuideKeyStatus").Text="Copy the link above and open it in your browser."; }
        };
        Btn("GuideSaveKey").Click+=delegate {
            var box=Get<PasswordBox>("GuideApiKey");
            SaveProviderKey(suggested,box,Get<TextBlock>("GuideKeyStatus"));
        };
        Btn("GuideRemoveKey").Click+=delegate {
            RemoveProviderKey(suggested,Get<PasswordBox>("GuideApiKey"),Get<TextBlock>("GuideKeyStatus"));
        };
        Btn("UseProvider").Click+=delegate {
            var box=Get<PasswordBox>("GuideApiKey");
            if(!String.IsNullOrWhiteSpace(box.Password)) {
                if(!SaveProviderKey(suggested,box,Get<TextBlock>("GuideKeyStatus"))) return;
            }
            Get<ComboBox>("Provider").SelectedItem=suggested;
            Get<TextBox>("Model").Text=Preset(suggested);
            Mode("Preview");
            Guide(false);
            string env=Credentials.EnvName(suggested);
            string ready=Credentials.Source(env)!="none"
                ?"Connected to "+(suggested=="Anthropic"?"Claude":suggested)+" in Preview. Choose a window to try a request."
                :"Model selected. Add your API key in Settings or Windows environment variables before running.";
            Status(ready);
        };
        Btn("SkipSetup").Click+=delegate { Guide(false); };
    }

    static string ProviderUrl(string name)
    {
        return name=="Anthropic"?"https://platform.claude.com/keys/api-keys":
            name=="OpenAI"?"https://platform.openai.com/api-keys":"https://aistudio.google.com/apikey";
    }

    static string KeyStatusText(string provider)
    {
        string env=Credentials.EnvName(provider);
        if(env==null) return "";
        string source=Credentials.Source(env);
        if(source=="credential") return "Key saved in Windows Credential Manager ("+env+").";
        if(source=="env") return "Using "+env+" from Windows environment.";
        return "No key saved yet. Paste your key or set "+env+" in Windows.";
    }

    bool SaveProviderKey(string provider, PasswordBox box, TextBlock feedback)
    {
        string env=Credentials.EnvName(provider);
        if(env==null) return false;
        try {
            Credentials.Save(env,box.Password);
            box.Clear();
            UpdateKeyStatuses();
            feedback.Text="Saved encrypted in Windows Credential Manager ("+env+"). Ready to use now.";
            return true;
        } catch(Exception e) {
            feedback.Text=e.Message;
            return false;
        }
    }

    void RemoveProviderKey(string provider, PasswordBox box, TextBlock feedback)
    {
        string env=Credentials.EnvName(provider);
        if(env==null) return;
        try {
            Credentials.Delete(env);
            box.Clear();
            UpdateKeyStatuses();
            feedback.Text=Credentials.Source(env)=="env"
                ?"Removed saved key. "+env+" is still set in your Windows environment."
                :"Removed saved key from Windows Credential Manager.";
        } catch(Exception e) {
            feedback.Text=e.Message;
        }
    }

    void UpdateKeyStatuses()
    {
        if(!String.IsNullOrEmpty(suggested)) {
            Get<TextBlock>("GuideKeyStatus").Text=KeyStatusText(suggested);
            Btn("GuideRemoveKey").IsEnabled=Credentials.Source(Credentials.EnvName(suggested))=="credential";
        }
        RefreshSettingsKey();
        string speechEnv=Credentials.EnvName(SpeechVendor);
        if(speechEnv!=null) {
            Get<TextBlock>("SpeechKeyStatus").Text=KeyStatusText(SpeechVendor);
            Btn("RemoveSpeechKey").IsEnabled=Credentials.Source(speechEnv)=="credential";
        }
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
        Get<TextBox>("ProviderSite").Text=ProviderUrl(name);
        Get<PasswordBox>("GuideApiKey").Clear();
        Get<TextBlock>("GuideKeyStatus").Text=KeyStatusText(name);
        Btn("GuideRemoveKey").IsEnabled=Credentials.Source(Credentials.EnvName(name))=="credential";
        Btn("UseProvider").Content="Use "+label+" in Preview";
    }

    void Guide(bool open)
    {
        if(LiveBusy || review || active!=null || recording!=null || voice.Transcribing || voice.Listening) return;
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
