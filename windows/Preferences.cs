using System;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

partial class Program
{
    public class Preferences {
        public string Provider, Model, Mode, Speech;
        public bool Dark;
        public int Limit;
    }
    bool preferencesChanged;
    static string VendorId(string providerName)
    {
        if(providerName=="Codex CLI") return "codex";
        if(providerName=="Local server") return "openai-compatible";
        return (providerName ?? "").ToLowerInvariant();
    }
    static bool IsLocalProvider(string providerOrName)
    {
        string v=VendorId(providerOrName);
        return v=="lmstudio" || v=="ollama" || v=="vllm" || v=="openai-compatible";
    }
    static bool IsLoopbackEndpoint(string endpoint)
    {
        if(String.IsNullOrEmpty(endpoint)) return true;
        Uri uri;
        return Uri.TryCreate(endpoint,UriKind.Absolute,out uri) && uri.Scheme=="http" &&
            (String.Equals(uri.Host,"localhost",StringComparison.OrdinalIgnoreCase) || uri.Host=="127.0.0.1");
    }
    static string DefaultLocalBaseUrl(string providerName)
    {
        switch(VendorId(providerName)) {
            case "ollama": return "http://localhost:11434/v1";
            case "vllm": return "http://localhost:8000/v1";
            case "openai-compatible": return "http://localhost:8080/v1";
            default: return "http://localhost:1234/v1";
        }
    }
    static bool ValidModel(string model)
    {
        return !String.IsNullOrEmpty(model) && Regex.IsMatch(model,@"\A[A-Za-z0-9._:/-]{1,150}\z")
            && !model.Contains("..") && !model.Contains("://") &&
            !Regex.IsMatch(model,@"^(sk-|AIza|ghp_|github_pat_|eyJ)",RegexOptions.IgnoreCase);
    }
    void BindPreferences()
    {
        var list=Get<ComboBox>("Provider");
        var limit=Get<ComboBox>("Limit");
        limit.ItemsSource=new[]{1,4,8,12,16};
        limit.SelectedItem=8;
        var custom=Get<CheckBox>("Remote");
        var models=Get<ComboBox>("Models");
        var endpoint=Get<TextBox>("Endpoint");
        Action reset=delegate {
            models.ItemsSource=null;
            models.Visibility=Visibility.Collapsed;
            endpoint.Visibility=custom.IsChecked==true?Visibility.Visible:Visibility.Collapsed;
        };
        list.SelectionChanged+=delegate {
            var selected=(string)list.SelectedItem;
            Get<StackPanel>("LocalServer").Visibility=IsLocalProvider(selected)?Visibility.Visible:Visibility.Collapsed;
            custom.IsChecked=false;
            reset();
            RefreshSettingsKey();
        };
        Btn("SettingsSaveKey").Click+=delegate {
            var provider=(string)list.SelectedItem;
            if(SaveProviderKey(provider,Get<PasswordBox>("SettingsApiKey"),Get<TextBlock>("SettingsKeyStatus")))
                Status("API key saved in Windows Credential Manager.");
        };
        Btn("SettingsRemoveKey").Click+=delegate {
            var provider=(string)list.SelectedItem;
            RemoveProviderKey(provider,Get<PasswordBox>("SettingsApiKey"),Get<TextBlock>("SettingsKeyStatus"));
        };
        RefreshSettingsKey();
        custom.Checked+=delegate {reset();Status("Enter a localhost http:// or trusted https:// address ending in /v1.");};
        custom.Unchecked+=delegate {reset();};
        endpoint.TextChanged+=delegate {reset();};
        Btn("Discover").Click+=delegate { Discover(); };
        models.SelectionChanged+=delegate {
            if(models.SelectedItem!=null) Get<TextBox>("Model").Text=(string)models.SelectedItem;
        };
    }
    void RefreshSettingsKey()
    {
        var provider=(string)Get<ComboBox>("Provider").SelectedItem;
        string env=Credentials.EnvName(provider);
        var section=Get<StackPanel>("ApiKeySection");
        section.Visibility=env!=null?Visibility.Visible:Visibility.Collapsed;
        if(env==null) return;
        Get<PasswordBox>("SettingsApiKey").Clear();
        Get<TextBlock>("SettingsKeyStatus").Text=KeyStatusText(provider);
        Btn("SettingsRemoveKey").IsEnabled=Credentials.Source(env)=="credential";
    }
    void LoadPreferences()
    {
        string path=Path.Combine(DataPath,"settings.json");
        try {
            if(File.Exists(path) && new FileInfo(path).Length<4096) {
                var p=new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(path));
                if(p!=null) {
                    int speech=Array.IndexOf(SpeechSpecs,p.Speech);
                    if(speech>=0) Get<ComboBox>("SpeechEngine").SelectedIndex=speech;
                    if(Get<ComboBox>("Provider").Items.Contains(p.Provider) && ValidModel(p.Model)) {
                        Get<ComboBox>("Provider").SelectedItem=p.Provider;
                        Get<TextBox>("Model").Text=p.Model;
                    }
                    if(Get<ComboBox>("Limit").Items.Contains(p.Limit)) Get<ComboBox>("Limit").SelectedItem=p.Limit;
                    if(!review && (p.Mode=="Drive" || p.Mode=="Background")) Mode(p.Mode);
                    Get<CheckBox>("Dark").IsChecked=p.Dark;
                }
            }
        } catch(Exception e) {Diagnostic("settings-read",e.GetType().Name);}
        if(review) return;
        foreach(string name in new[]{"Limit","Provider","SpeechEngine"})
            Get<ComboBox>(name).SelectionChanged+=delegate {preferencesChanged=true;};
        Get<TextBox>("Model").TextChanged+=delegate {preferencesChanged=true;};
        Get<CheckBox>("Dark").Click+=delegate {preferencesChanged=true;};
    }
    void SavePreferences()
    {
        if(!preferencesChanged || review || exportOnly) return;
        string model=Get<TextBox>("Model").Text.Trim();
        bool save=ValidModel(model);
        var p=new Preferences { Speech=SpeechSpec, Provider=save?(string)Get<ComboBox>("Provider").SelectedItem:"Codex CLI",
            Model=save?model:"default",Mode=mode,Dark=Get<CheckBox>("Dark").IsChecked==true,
            Limit=(int)Get<ComboBox>("Limit").SelectedItem };
        try {
            Directory.CreateDirectory(DataPath);
            string path=Path.Combine(DataPath,"settings.json");
            string temp=path+"."+Guid.NewGuid().ToString("N");
            File.WriteAllText(temp,new JavaScriptSerializer().Serialize(p));
            if(File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path);
        } catch(Exception e) {Diagnostic("settings-write",e.GetType().Name);}
    }
    string Server()
    {
        // Resolve the same endpoint for discovery and inference. CLI defaults may differ.
        if(Get<CheckBox>("Remote").IsChecked!=true)
            return DefaultLocalBaseUrl((string)Get<ComboBox>("Provider").SelectedItem);
        Uri uri;
        string value=Get<TextBox>("Endpoint").Text.Trim().TrimEnd('/');
        bool loopback=Regex.IsMatch(value,@"\Ahttp://(localhost|127\.0\.0\.1)(:[0-9]+)?/v1\z",RegexOptions.IgnoreCase);
        bool remoteHttps=Regex.IsMatch(value,@"\Ahttps://[a-zA-Z0-9.-]+(:[0-9]+)?/v1\z");
        if(!Uri.TryCreate(value,UriKind.Absolute,out uri) || (!loopback && !remoteHttps) ||
           uri.UserInfo!="" || uri.Query!="" || uri.Fragment!="" || uri.AbsolutePath!="/v1") {
            Status("Use a localhost http:// or remote https:// address ending in /v1, without credentials.");
            return null;
        }
        return uri.AbsoluteUri;
    }
    public class ModelList {
        public class Item {public string id {get;set;}}
        public Item[] data {get;set;}
    }
    public class OllamaTagList {
        public class Item {public string name {get;set;}}
        public Item[] models {get;set;}
    }
    static System.Collections.Generic.List<string> ParseDiscoveredModels(string raw, bool ollamaLocal)
    {
        var names=new System.Collections.Generic.List<string>();
        var ser=new JavaScriptSerializer();
        if(ollamaLocal) {
            var tags=ser.Deserialize<OllamaTagList>(raw);
            if(tags!=null && tags.models!=null)
                foreach(var item in tags.models) if(item!=null && ValidModel(item.name)) names.Add(item.name);
        } else {
            var result=ser.Deserialize<ModelList>(raw);
            if(result!=null && result.data!=null)
                foreach(var item in result.data) if(item!=null && ValidModel(item.id)) names.Add(item.id);
        }
        return names;
    }
    async void Discover()
    {
        string providerName=(string)Get<ComboBox>("Provider").SelectedItem;
        bool isOllama=VendorId(providerName)=="ollama";
        string server=Server();
        if(server==null) return;
        if(!IsLoopbackEndpoint(server) && MessageBox.Show(win,"Request model names from "+server+"? No screenshots will be sent.",
           "Check server",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
        var models=Get<ComboBox>("Models");
        models.Visibility=Visibility.Collapsed;
        Btn("Discover").IsEnabled=false;
        Status("Looking for models…");
        try {
            using(var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false})) {
                client.Timeout=TimeSpan.FromSeconds(6);
                client.MaxResponseContentBufferSize=524288;
                bool ollamaLocal=isOllama && Get<CheckBox>("Remote").IsChecked!=true;

                string url=ollamaLocal?"http://localhost:11434/api/tags":server+"/models";
                string raw=await client.GetStringAsync(url);
                if(closing || active!=null || (string)Get<ComboBox>("Provider").SelectedItem!=providerName || server!=Server()) return;
                var names=ParseDiscoveredModels(raw,ollamaLocal);
                models.ItemsSource=names;
                if(names.Count>0) models.Visibility=Visibility.Visible;
                Status(names.Count>0?"Choose a vision model from the list.":"No models found. Load a model on the server.");
            }
        } catch(Exception e) {
            Diagnostic("discovery",e.GetType().Name);
            if(!closing && active==null) Status("Could not list models. Check that "+providerName+" is running or enter the model ID manually.");
        } finally {Btn("Discover").IsEnabled=true;}
    }
}
