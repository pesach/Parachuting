using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

partial class Program
{
    // Persist only an executable path and one user-approved label or note.
    // Requests, titles, window handles and permissions never survive in the library.
    const string LibraryKey=@"Software\Parachuting\Library";
    public class LibraryEntry { public string App, Button, Note; }

    static bool SameApp(string a,string b) {
        return !String.IsNullOrEmpty(a) && String.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    }

    static string EntryId(LibraryEntry item)
    {
        using(var sha=SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(
                item.App.ToUpperInvariant()+"\0"+(item.Button ?? "").ToUpperInvariant())));
    }

    static LibraryEntry ReadEntry(RegistryKey key,string id)
    {
        var bytes=key.GetValue(id) as byte[];
        if(bytes==null) return null;
        var data=ProtectedData.Unprotect(bytes,Encoding.UTF8.GetBytes(id),DataProtectionScope.CurrentUser);
        var entry=new JavaScriptSerializer().Deserialize<LibraryEntry>(Encoding.UTF8.GetString(data));
        if(entry==null || !Path.IsPathRooted(entry.App) || EntryId(entry)!=id ||
           (entry.Button!=null && entry.Note!=null) || !SafeReviewText(entry.Button ?? entry.Note))
            throw new InvalidDataException();
        return entry;
    }

    bool HistoryReady()
    {
        if(active==null && !closing && !loadingReview && !Guiding && recording==null &&
            !voice.Transcribing && !voice.Listening && taskQueue.Count==0) return true;
        Status("Finish the current task or recording first.");
        return false;
    }

    void StoreEntry(LibraryEntry item,bool remove)
    {
        if(!HistoryReady()) return;
        try {
            var id=EntryId(item);
            using(var key=Registry.CurrentUser.CreateSubKey(LibraryKey)) {
                if(remove) key.DeleteValue(id,false);
                else {
                    var bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(item));
                    key.SetValue(id,ProtectedData.Protect(bytes,Encoding.UTF8.GetBytes(id),DataProtectionScope.CurrentUser),
                        RegistryValueKind.Binary);
                }
            }
            RenderHistory();
            Status(remove?"Removed from this PC.":"Saved for this Windows account.");
        } catch(Exception) {Status("Could not update saved items. Check Windows account access.");}
    }

    void SaveRoutine(string app,string button)
    {
        if(MessageBox.Show(win,"Save the button “"+button+"” for "+Path.GetFileName(app)+"?\n\n"+
            "You choose the window and review the button again each time. No request text or permission is saved.",
            "Save routine",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
            StoreEntry(new LibraryEntry {App=app,Button=button},false);
    }

    // A task may omit its note or cancel. A note never alters the planner settings or action approval.
    bool ReviewAppNote(string appPath,out string note)
    {
        note="";
        if(review || String.IsNullOrEmpty(appPath)) return true;
        try {
            using(var key=Registry.CurrentUser.OpenSubKey(LibraryKey)) {
                if(key==null) return true;
                var item=ReadEntry(key,EntryId(new LibraryEntry {App=appPath}));
                if(item==null || !SameApp(item.App,appPath)) return true;
                var answer=MessageBox.Show(win,"Include this "+Path.GetFileName(appPath)+
                    " note with the request to your selected model?\n\n"+item.Note+
                    "\n\nChoose No to continue without the note.", "Review app note",
                    MessageBoxButton.YesNoCancel,MessageBoxImage.Question,MessageBoxResult.No);
                if(answer==MessageBoxResult.Yes) note=item.Note;
                return answer==MessageBoxResult.Yes || answer==MessageBoxResult.No;
            }
        } catch(Exception) {Status("Could not read the saved note. Request cancelled.");return false;}
    }

    static Button LibraryButton(string text,Action action)
    {
        var b=new Button {Content=text,FontSize=11,Padding=new Thickness(7,3,7,3),Margin=new Thickness(0,2,4,2)};
        b.SetResourceReference(Button.BackgroundProperty,"Tile");
        b.Click+=delegate {action();};
        return b;
    }

    void ReviewRoutine(LibraryEntry item)
    {
        if(!HistoryReady() || review) return;
        try {
            if(Target.SelectedValue==null) {Status("Choose the matching app window first.");return;}
            long hwnd=(long)Target.SelectedValue;
            Desktop.Identity(hwnd);
            if(!SameApp(Desktop.AppPath(hwnd),item.App)) {
                Status("Choose the original "+Path.GetFileName(item.App)+" window or save a new routine.");
                return;
            }
            string title=((KeyValuePair<long,string>)Target.SelectedItem).Value;
            Get<Border>("HistoryPanel").Visibility=Visibility.Collapsed;
            ExecuteTask(hwnd,title,mode,"Click the "+item.Button+" button",null,item.Button,item.App);
        } catch(Exception) {Status("Window unavailable. Refresh and choose the original app.");}
    }

    void RenderLibrary(StackPanel list)
    {
        var box=new StackPanel();
        var card=new Border {Child=box,CornerRadius=new CornerRadius(8),Padding=new Thickness(8),Margin=new Thickness(0,2,0,6)};
        card.SetResourceReference(Border.BackgroundProperty,"Surface");
        list.Children.Add(card);
        box.Children.Add(new TextBlock {Text="Saved routines and app notes",FontWeight=FontWeights.SemiBold,FontSize=12});
        var editor=new StackPanel();
        box.Children.Add(editor);
        Action<string,string> edit=(app,note)=>{
            if(!HistoryReady()) return;
            editor.Children.Clear();
            editor.Children.Add(new TextBlock {Text="Note for "+Path.GetFileName(app)+" · Applies to every window of this app, including browser tabs. You choose when to share it.",
                ToolTip=app,FontSize=12,TextWrapping=TextWrapping.Wrap});
            var input=new TextBox {Text=note,MaxLength=400,TextWrapping=TextWrapping.Wrap,MaxHeight=100,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(0,4,0,2)};
            input.SetResourceReference(FrameworkElement.StyleProperty,"SettingsField");
            System.Windows.Automation.AutomationProperties.SetName(input,"Note for "+Path.GetFileName(app));
            editor.Children.Add(input);
            var buttons=new WrapPanel();
            buttons.Children.Add(LibraryButton("Save note",delegate {
                string value=input.Text.Trim();
                if(!SafeReviewText(value)) {Status("Enter a short note without hidden characters.");return;}
                StoreEntry(new LibraryEntry {App=app,Note=value},false);
            }));
            buttons.Children.Add(LibraryButton("Cancel",delegate {RenderHistory();}));
            editor.Children.Add(buttons);
            input.Focus();
        };
        editor.Children.Add(LibraryButton("Note for selected app",delegate {
            if(!HistoryReady()) return;
            if(Target.SelectedValue==null) {Status("Select an app window first.");return;}
            try {
                long hwnd=(long)Target.SelectedValue;
                Desktop.Identity(hwnd);
                string path=Desktop.AppPath(hwnd);
                using(var key=Registry.CurrentUser.OpenSubKey(LibraryKey)) {
                    var entry=key==null?null:ReadEntry(key,EntryId(new LibraryEntry {App=path}));
                    edit(path,entry==null?"":entry.Note);
                }
            } catch(Exception) {Status("Choose an available app window and try again.");}
        }));
        try {
            using(var key=Registry.CurrentUser.OpenSubKey(LibraryKey)) {
                if(key==null || key.ValueCount==0) {
                    box.Children.Add(new TextBlock {Text="Review a named button click to save a routine.",FontSize=11,TextWrapping=TextWrapping.Wrap});
                    return;
                }
                foreach(var id in key.GetValueNames()) {
                    var item=ReadEntry(key,id);
                    if(item==null) continue;
                    string label=Path.GetFileName(item.App)+" · "+(item.Button==null?"App note":item.Button);
                    box.Children.Add(new TextBlock {Text=label,ToolTip=item.App,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,1)});
                    var row=new WrapPanel();
                    row.Children.Add(item.Button==null?LibraryButton("Edit",()=>edit(item.App,item.Note)):
                        LibraryButton("Review",()=>ReviewRoutine(item)));
                    row.Children.Add(LibraryButton("Remove",delegate {
                        if(MessageBox.Show(win,"Remove "+label+" from this PC?","Remove saved item",
                            MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
                            StoreEntry(item,true);
                    }));
                    box.Children.Add(row);
                }
            }
        } catch(Exception) {
            box.Children.Add(new TextBlock {Text="Some saved items could not be read. Reopen History to retry.",TextWrapping=TextWrapping.Wrap});
        }
    }
}
