using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

public static partial class Desktop
{
    const string PrivacyKey=@"Software\Parachuting\NeverShare";
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder name,int count);
    [DllImport("kernel32")] static extern IntPtr OpenProcess(int access,bool inherit,int pid);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process,int flags,StringBuilder path,ref int length);
    [DllImport("kernel32")] static extern bool GetProcessTimes(IntPtr process,out long created,out long exited,out long kernel,out long user);
    [DllImport("advapi32")] static extern bool OpenProcessToken(IntPtr process,int access,out IntPtr token);
    [DllImport("advapi32")] static extern bool GetTokenInformation(IntPtr token,int kind,out int value,int size,out int length);

    static bool IsShellSurface(IntPtr h)
    {
        var name=new StringBuilder(256);
        if(GetClassName(h,name,name.Capacity)==0) return true;
        switch(name.ToString()) {
            case "Progman": case "WorkerW": case "Shell_TrayWnd": case "Shell_SecondaryTrayWnd": return true;
            default: return false;
        }
    }

    static string ProcessPath(Target t,bool checkElevation)
    {
        const string denied="Windows restricted this app. Select a regular window running without administrator privileges.";
        var process=OpenProcess(0x1000,false,t.Pid); // PROCESS_QUERY_LIMITED_INFORMATION
        Require(process!=IntPtr.Zero,denied);
        try {
            long created,exited,kernel,user;
            Require(GetProcessTimes(process,out created,out exited,out kernel,out user) &&
                created==t.Started && exited==0,"The selected app changed. Refresh and select it again.");
            if(checkElevation) {
                IntPtr token;
                Require(OpenProcessToken(process,8,out token),denied);
                try {
                    int elevated,length;
                    Require(GetTokenInformation(token,20,out elevated,4,out length),denied);
                    Require(elevated==0,"This app runs as administrator. Open it normally before using Parachuting.");
                } finally {CloseHandle(token);}
            }
            int lengthChars=1024;
            var path=new StringBuilder(lengthChars);
            if(!QueryFullProcessImageName(process,0,path,ref lengthChars)) {
                lengthChars=32768;
                path=new StringBuilder(lengthChars);
                Require(QueryFullProcessImageName(process,0,path,ref lengthChars),denied);
            }
            Require(lengthChars>0,denied);
            return Path.GetFullPath(path.ToString());
        } finally {CloseHandle(process);}
    }

    /// Resolves the executable of an enumerated window for local identity checks only.
    /// Use Identity before accessing pixels or controls. Excluded apps remain manageable here.
    public static string AppPath(long hwnd)
    {
        return ProcessPath(Owner(new IntPtr(hwnd)),false);
    }

    // Several Store apps may share one frame host. Its path is safe for a broad
    // privacy block, but cannot identify a unique app for reusable preferences.
    public static bool CanBindApp(string path)
    {
        if(String.IsNullOrWhiteSpace(path)) return false;
        string name=Path.GetFileName(path);
        return !String.IsNullOrWhiteSpace(name) &&
            !String.Equals(name,"ApplicationFrameHost.exe",StringComparison.OrdinalIgnoreCase);
    }

    // Match all copies by image name so app updates and versioned install directories stay blocked.
    static bool Blocked(string app)
    {
        using(var key=Registry.CurrentUser.OpenSubKey(PrivacyKey))
            return key!=null && key.GetValue(app,null,RegistryValueOptions.DoNotExpandEnvironmentNames)!=null;
    }

    public static bool IsExcluded(long hwnd)
    {
        return Blocked(Path.GetFileName(AppPath(hwnd)));
    }

    internal static string[] Exclusions()
    {
        using(var key=Registry.CurrentUser.OpenSubKey(PrivacyKey))
            return key==null?new string[0]:key.GetValueNames();
    }

    internal static void Exclude(long hwnd)
    {
        string app=Path.GetFileName(AppPath(hwnd));
        using(var key=Registry.CurrentUser.CreateSubKey(PrivacyKey))
            key.SetValue(app,1,RegistryValueKind.DWord);
    }

    internal static void AllowApp(string app)
    {
        using(var key=Registry.CurrentUser.OpenSubKey(PrivacyKey,true))
            if(key!=null) key.DeleteValue(app,false);
    }
}

partial class Program
{
    void BindPrivacy()
    {
        var section=new StackPanel {Margin=new Thickness(0,10,0,8)};
        var header=new TextBlock {Text="Never share",FontWeight=FontWeights.SemiBold};
        const string ordinaryHint="Block capture and control for all windows with the same executable name.";
        const string hostHint="Several Store apps share ApplicationFrameHost.exe. Blocking it affects all apps using this host.";
        var hint=new TextBlock {Text=ordinaryHint,
            TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(0,4,0,6)};
        hint.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        var add=new Button {Content="Block selected app"};
        add.SetResourceReference(Button.BackgroundProperty,"Tile");
        var rows=new StackPanel();
        section.Children.Add(header);
        section.Children.Add(hint);
        section.Children.Add(add);
        section.Children.Add(rows);
        Get<StackPanel>("Options").Children.Add(section);
        Action render=null;
        render=delegate {
            rows.Children.Clear();
            hint.Text=ordinaryHint;
            add.IsEnabled=false;
            add.ToolTip=null;
            add.Content="Select a window to block its app";
            try {
                var names=Desktop.Exclusions();
                Array.Sort(names,StringComparer.OrdinalIgnoreCase);
                foreach(string name in names) {
                    string label=Desktop.CanBindApp(name)?name:"All apps using ApplicationFrameHost.exe";
                    var allow=new Button {Content="Unblock",ToolTip=label};
                    allow.SetResourceReference(Button.BackgroundProperty,"Tile");
                    var row=new DockPanel {Margin=new Thickness(0,5,0,0)};
                    DockPanel.SetDock(allow,Dock.Right);
                    row.Children.Add(allow);
                    row.Children.Add(new TextBlock {Text=label,ToolTip=label,TextWrapping=TextWrapping.Wrap,
                        VerticalAlignment=VerticalAlignment.Center});
                    rows.Children.Add(row);
                    allow.Click+=delegate {
                        if(MessageBox.Show(win,"Allow capture and control of "+label+" again?","Remove block",
                            MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                        try {Desktop.AllowApp(name);Status("Removed app from Never share.");}
                        catch(Exception) {Status("Could not remove this block. Check Windows permissions.");}
                        render();
                    };
                }
                if(Target.SelectedValue==null) return;
                long hwnd=(long)Target.SelectedValue;
                string app=Path.GetFileName(Desktop.AppPath(hwnd));
                bool blocked=Desktop.IsExcluded(hwnd);
                bool shared=!Desktop.CanBindApp(app);
                if(shared) hint.Text=hostHint;
                add.Content=new TextBlock {Text=(blocked?"Blocked · ":"Block ")+(shared?"all apps using this host":app),
                    TextTrimming=TextTrimming.CharacterEllipsis};
                add.ToolTip=shared?hostHint:app;
                add.IsEnabled=!blocked;
            } catch(Exception) {Status("Cannot check app privacy. Refresh and choose a window again.");}
        };
        section.IsVisibleChanged+=delegate {if(section.IsVisible) render();};
        Target.SelectionChanged+=delegate {if(section.IsVisible) render();};
        add.Click+=delegate {
            if(Target.SelectedValue==null) return;
            bool shared;
            try {
                long hwnd=(long)Target.SelectedValue;
                shared=!Desktop.CanBindApp(Desktop.AppPath(hwnd));
                if(shared && MessageBox.Show(win,hostHint+" Block all these apps?","Block shared host",
                    MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                Desktop.Exclude(hwnd);
            } catch(Exception) {Status("Could not block this app. Refresh and check Windows permissions.");return;}

            // A watch may have closed since its last poll. The block already succeeded.
            if(watched!=null) {
                bool blocked;
                try {blocked=Desktop.IsExcluded(watched.Window);}
                catch(Exception) {blocked=false; StopWatch("Watch ended. Window unavailable.");}
                if(blocked) StopWatch("Watch stopped. App blocked.");
            }
            Status(shared?"All apps using ApplicationFrameHost.exe are blocked.":"App blocked. Parachuting cannot capture or control it.");
            render();
        };
    }

}
