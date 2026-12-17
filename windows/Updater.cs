using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

partial class Program
{
    public class ReleaseAsset {
        public string name {get;set;}
        public string browser_download_url {get;set;}
    }
    public class ReleaseInfo {
        public string tag_name {get;set;}
        public string name {get;set;}
        public bool draft {get;set;}
        public ReleaseAsset[] assets {get;set;}
    }
    string pendingSetupUrl, pendingSumsUrl, pendingTag;

    static string CurrentVersionTag()
    {
        var attr=(AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
            typeof(Program).Assembly,typeof(AssemblyInformationalVersionAttribute));
        return attr!=null && !String.IsNullOrWhiteSpace(attr.InformationalVersion)
            ? "v"+attr.InformationalVersion.TrimStart('v','V') : "v0.1.0";
    }

    static int[] ParseVersionTag(string tag)
    {
        if(String.IsNullOrWhiteSpace(tag)) return null;
        var m=Regex.Match(tag.Trim(),@"\Av?(\d+)\.(\d+)\.(\d+)(?:-preview\.(\d+))?\z",RegexOptions.IgnoreCase);
        if(!m.Success) return null;
        int major=Int32.Parse(m.Groups[1].Value);
        int minor=Int32.Parse(m.Groups[2].Value);
        int patch=Int32.Parse(m.Groups[3].Value);
        int isStable=m.Groups[4].Success?0:1;
        int preview=m.Groups[4].Success?Int32.Parse(m.Groups[4].Value):0;
        return new[]{major,minor,patch,isStable,preview};
    }

    static int CompareTags(string currentTag,string candidateTag)
    {
        var a=ParseVersionTag(currentTag);
        var b=ParseVersionTag(candidateTag);
        if(a==null || b==null) return 0;
        for(int i=0;i<a.Length;i++) if(a[i]!=b[i]) return a[i].CompareTo(b[i]);
        return 0;
    }

    static string ParseChecksum(string shaSums,string fileName)
    {
        if(String.IsNullOrWhiteSpace(shaSums) || String.IsNullOrWhiteSpace(fileName)) return null;
        foreach(string raw in shaSums.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)) {
            var m=Regex.Match(raw.Trim(),@"\A([A-Fa-f0-9]{64})\s+\*?(.+)\z");
            if(m.Success && String.Equals(m.Groups[2].Value.Trim(),fileName,StringComparison.OrdinalIgnoreCase))
                return m.Groups[1].Value.ToLowerInvariant();
        }
        return null;
    }

    static bool IsOfficialDownload(string url)
    {
        return !String.IsNullOrEmpty(url) &&
            url.StartsWith("https://github.com/pesach/Parachuting/releases/download/",StringComparison.OrdinalIgnoreCase);
    }

    void BindUpdater()
    {
        Btn("CheckUpdates").Click+=delegate { CheckForUpdates(); };
        Btn("InstallUpdate").Click+=delegate { DownloadAndInstallUpdate(); };
        string exeDir=Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        string home=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string installedRoot=String.IsNullOrEmpty(home)?"":Path.Combine(home,"Programs","Parachuting");
        string uninstaller=Path.Combine(exeDir,"Uninstall.exe");
        if(!review && !String.IsNullOrEmpty(installedRoot) &&
           String.Equals(exeDir,installedRoot,StringComparison.OrdinalIgnoreCase) && File.Exists(uninstaller)) {
            var btn=Btn("UninstallApp");
            btn.Visibility=Visibility.Visible;
            btn.Click+=delegate {
                if(LiveBusy || active!=null || recording!=null) { Status("Stop active tasks before uninstalling."); return; }
                try {
                    Process.Start(new ProcessStartInfo(uninstaller) { UseShellExecute=false });
                    win.Close();
                } catch(Exception e) { Diagnostic("uninstall",e.GetType().Name); Status("Could not start uninstaller."); }
            };
        }
    }

    static async Task<ReleaseInfo> FindUpdate(HttpClient client,string current)
    {
        // GitHub can list preview.10 after preview.2. Compare every page numerically.
        const int pageSize=20;
        var serializer=new JavaScriptSerializer();
        ReleaseInfo newest=null;
        for(int page=1;;page++) {
            string url="https://api.github.com/repos/pesach/Parachuting/releases?per_page="+pageSize+"&page="+page;
            string raw=await client.GetStringAsync(url).ConfigureAwait(false);
            var list=serializer.Deserialize<ReleaseInfo[]>(raw);
            if(list==null) throw new InvalidDataException();
            foreach(var rel in list) {
                if(rel==null || rel.draft || ParseVersionTag(rel.tag_name)==null) continue;
                if(CompareTags(current,rel.tag_name)<0 && (newest==null || CompareTags(newest.tag_name,rel.tag_name)<0))
                    newest=rel;
            }
            if(list.Length<pageSize) return newest;
        }
    }

    async void CheckForUpdates()
    {
        var btn=Btn("CheckUpdates");
        btn.IsEnabled=false;
        Get<Border>("UpdateBanner").Visibility=Visibility.Collapsed;
        pendingSetupUrl=pendingSumsUrl=pendingTag=null;
        Status("Checking GitHub for updates…");
        try {
            using(var client=new HttpClient()) {
                client.Timeout=TimeSpan.FromSeconds(10);
                client.MaxResponseContentBufferSize=524288;
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Parachuting-Windows");
                string current=CurrentVersionTag();
                var newest=await FindUpdate(client,current);
                if(closing) return;
                if(newest==null) { Status("You are up to date ("+current+")."); return; }
                string setupUrl=null, sumsUrl=null;
                if(newest.assets!=null) {
                    foreach(var a in newest.assets) {
                        if(a==null) continue;
                        if(String.Equals(a.name,"ParachutingSetup.exe",StringComparison.OrdinalIgnoreCase)) setupUrl=a.browser_download_url;
                        if(String.Equals(a.name,"SHA256SUMS.txt",StringComparison.OrdinalIgnoreCase)) sumsUrl=a.browser_download_url;
                    }
                }
                if(!IsOfficialDownload(setupUrl) || !IsOfficialDownload(sumsUrl)) {
                    Status("Update "+newest.tag_name+" found, but verified installer checksums are not attached yet.");
                    return;
                }
                pendingTag=newest.tag_name; pendingSetupUrl=setupUrl; pendingSumsUrl=sumsUrl;
                Get<TextBlock>("UpdateInfo").Text="Update available: "+newest.tag_name+" (installed: "+current+"). Settings and saved API keys are preserved.";
                Get<Border>("UpdateBanner").Visibility=Visibility.Visible;
                Status("Update "+newest.tag_name+" is available.");
            }
        } catch(Exception e) {
            Diagnostic("update-check",e.GetType().Name);
            if(!closing) Status("Could not check for updates right now.");
        } finally { btn.IsEnabled=true; }
    }

    async void DownloadAndInstallUpdate()
    {
        if(String.IsNullOrEmpty(pendingSetupUrl) || String.IsNullOrEmpty(pendingSumsUrl)) return;
        var btn=Btn("InstallUpdate");
        btn.IsEnabled=false;
        Status("Downloading "+pendingTag+" and verifying SHA-256…");
        string folder=Path.Combine(Path.GetTempPath(),"Parachuting-Update-"+Guid.NewGuid().ToString("N"));
        try {
            Directory.CreateDirectory(folder);
            string setupPath=Path.Combine(folder,"ParachutingSetup.exe");
            using(var client=new HttpClient()) {
                client.Timeout=TimeSpan.FromMinutes(3);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Parachuting-Windows");
                string sumsText=await client.GetStringAsync(pendingSumsUrl);
                string expected=ParseChecksum(sumsText,"ParachutingSetup.exe");
                if(expected==null) { Status("Update aborted: missing SHA-256 entry in SHA256SUMS.txt."); return; }
                using(var stream=await client.GetStreamAsync(pendingSetupUrl))
                using(var file=File.Create(setupPath))
                    await stream.CopyToAsync(file);
                string actual;
                using(var sha=SHA256.Create())
                using(var file=File.OpenRead(setupPath))
                    actual=BitConverter.ToString(sha.ComputeHash(file)).Replace("-","").ToLowerInvariant();
                if(!String.Equals(actual,expected,StringComparison.OrdinalIgnoreCase)) {
                    File.Delete(setupPath);
                    Status("Update aborted: installer SHA-256 mismatch.");
                    return;
                }
            }
            if(closing) return;
            Status("Verified "+pendingTag+". Launching installer…");
            Process.Start(new ProcessStartInfo(setupPath) { UseShellExecute=false });
            win.Close();
        } catch(Exception e) {
            Diagnostic("update-download",e.GetType().Name);
            if(!closing) Status("Could not download or verify update.");
        } finally { btn.IsEnabled=true; }
    }
}
