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
        return Desktop.CanBindApp(a) && String.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    }

    static string EntryId(LibraryEntry item)
    {
        using(var sha=SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(
                item.App.ToUpperInvariant()+"\0"+(item.Button ?? "").ToUpperInvariant())));
    }

    static LibraryEntry ReadEntry(RegistryKey key,string id)
    {
        // Registry access failures must never be mistaken for damaged data.
        object stored=key.GetValue(id,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
        if(stored==null) return null;
        var bytes=stored as byte[];
        if(bytes==null) throw new InvalidDataException();
        try {
            var data=ProtectedData.Unprotect(bytes,Encoding.UTF8.GetBytes(id),DataProtectionScope.CurrentUser);
            var entry=new JavaScriptSerializer().Deserialize<LibraryEntry>(new UTF8Encoding(false,true).GetString(data));
            if(entry==null || !Path.IsPathRooted(entry.App) || EntryId(entry)!=id ||
               (entry.Button!=null && entry.Note!=null) || !SafeReviewText(entry.Button ?? entry.Note))
                throw new InvalidDataException();
            return entry;
        } catch(CryptographicException) {throw new InvalidDataException();}
          catch(ArgumentException) {throw new InvalidDataException();}
          catch(InvalidOperationException) {throw new InvalidDataException();}
    }

    void RemoveUnreadable(string id)
    {
        if(!HistoryReady()) return;
        if(MessageBox.Show(win,"Remove this unreadable note or routine from this PC? This cannot be undone.",
            "Remove unreadable item",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes ||
            !HistoryReady()) return;
        try {
            using(var key=Registry.CurrentUser.OpenSubKey(LibraryKey,true)) {
                // A different session may have repaired this item while History was open.
                if(key!=null) {
                    try {ReadEntry(key,id);}
                    catch(InvalidDataException) {
                        key.DeleteValue(id,false);
                        Status("Removed the unreadable item from this PC.");
                    }
                }
            }
            RenderHistory();
        } catch(Exception) {Status("Could not update saved items. Check Windows account access.");}
    }

    bool HistoryReady()
    {
        if(!LiveBusy && active==null && !closing && !loadingReview && !Guiding && recording==null &&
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

    // Return only the current app's note. The caller handles consent and unreadable entries.
    string ReadAppNote(string appPath)
    {
        if(review || String.IsNullOrEmpty(appPath)) return "";
        using(var key=Registry.CurrentUser.OpenSubKey(LibraryKey)) {
            if(key==null) return "";
            var item=ReadEntry(key,EntryId(new LibraryEntry {App=appPath}));
            return item!=null && SameApp(item.App,appPath) ? item.Note ?? "" : "";
        }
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
                if(!Desktop.CanBindApp(path)) {Status("Shared Windows hosts cannot have app notes.");return;}
                edit(path,ReadAppNote(path));
            } catch(InvalidDataException) {
                Status("This note cannot be read. Remove the unreadable item in History before saving a new note.");
            } catch(Exception) {Status("Choose an available app window and try again.");}
        }));
        try {
            using(var key=Registry.CurrentUser.OpenSubKey(LibraryKey)) {
                if(key==null || key.ValueCount==0) {
                    box.Children.Add(new TextBlock {Text="Review a named button click to save a routine.",FontSize=11,TextWrapping=TextWrapping.Wrap});
                    return;
                }
                foreach(var id in key.GetValueNames()) {
                    LibraryEntry item;
                    try {item=ReadEntry(key,id);}
                    catch(InvalidDataException) {
                        box.Children.Add(new TextBlock {Text="Saved item unavailable for this Windows account.",
                            FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,1)});
                        box.Children.Add(LibraryButton("Remove unreadable item",()=>RemoveUnreadable(id)));
                        continue;
                    }
                    catch(Exception) {
                        box.Children.Add(new TextBlock {Text="Cannot access this item. Reopen History to retry.",
                            FontSize=12,TextWrapping=TextWrapping.Wrap});
                        continue;
                    }
                    if(item==null) continue;
                    string label=Path.GetFileName(item.App)+" · "+(item.Button==null?"App note":item.Button);
                    box.Children.Add(new TextBlock {Text=label,ToolTip=item.App,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,1)});
                    var row=new WrapPanel();
                    if(!Desktop.CanBindApp(item.App))
                        row.Children.Add(new TextBlock {Text="Unavailable for shared Windows hosts.",TextWrapping=TextWrapping.Wrap});
                    else row.Children.Add(item.Button==null?LibraryButton("Edit",()=>edit(item.App,item.Note)):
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
