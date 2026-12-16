using System;
using System.IO;
using System.Speech.Synthesis;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

partial class Program
{
    readonly CheckBox teach = new CheckBox { Content="Show me how", FontSize=12 };
    readonly CheckBox askArea = new CheckBox { Content="Ask about this area", FontSize=12 };
    readonly CheckBox narrate = new CheckBox { Content="Speak replies on this PC", Margin=new Thickness(0,5,0,6) };
    SpeechSynthesizer speaking;
    // The pause belongs to the whole playback sequence, including Repeat.
    bool pausedHands;
    bool Narrating { get { return speaking!=null; } }
    bool Walkthrough { get { return teach.IsChecked==true; } }
    bool AreaOnly { get { return askArea.IsChecked==true; } }
    WrapPanel previewTools;

    void BindPreviewTools()
    {
        var input=Get<StackPanel>("Inputs");
        previewTools=new WrapPanel { Margin=new Thickness(0,0,0,9) };
        previewTools.SetBinding(UIElement.IsEnabledProperty,new System.Windows.Data.Binding("IsEnabled") {Source=Target});
        foreach(var box in new[]{teach,askArea,narrate})
            box.SetResourceReference(Control.ForegroundProperty,"Ink");
        teach.Margin=new Thickness(0,0,12,0);
        previewTools.Children.Add(teach);
        previewTools.Children.Add(askArea);
        input.Children.Insert(input.Children.IndexOf(Get<TextBlock>("Hint"))+1,previewTools);
        Get<StackPanel>("Options").Children.Insert(0,narrate);
        teach.Checked+=delegate { askArea.IsChecked=false; UpdatePreviewTools(); };
        askArea.Checked+=delegate { teach.IsChecked=false; UpdatePreviewTools(); };
        teach.Unchecked+=delegate { UpdatePreviewTools(); };
        askArea.Unchecked+=delegate { UpdatePreviewTools(); };
        narrate.Unchecked+=delegate { StopNarration(true); };
        win.Closing+=delegate { StopNarration(); };
        UpdatePreviewTools();
    }

    void UpdatePreviewTools()
    {
        if(previewTools==null) return;
        if(mode!="Preview") {
            teach.IsChecked=false;
            askArea.IsChecked=false;
        }
        previewTools.Visibility=!review && mode=="Preview"?Visibility.Visible:Visibility.Collapsed;
        if(mode=="Preview")
            Get<TextBlock>("Hint").Text=AreaOnly?"Run to select and review a crop before sharing.":
                Walkthrough?"You do each step. Next checks the window again.":
                "See the next step without sending input.";
    }

    void RestoreHands()
    {
        bool resume=pausedHands;
        pausedHands=false;
        if(resume && !closing && !voice.Listening && !voice.Transcribing && recording==null)
            Hands.IsChecked=true;
    }

    void StopNarration(bool resume=false)
    {
        // Clear ownership before cancelling. Late callbacks must not restart the mic.
        var reader=speaking;
        speaking=null;
        if(!resume) pausedHands=false;
        if(reader!=null) {
            try {reader.SpeakAsyncCancelAll();}
            catch(InvalidOperationException) {}
            finally {reader.Dispose();}
        }
        if(resume) RestoreHands();
    }

    void SpeakReply(string words)
    {
        if(closing || narrate.IsChecked!=true || String.IsNullOrWhiteSpace(words)) return;
        bool previouslyListening=pausedHands || (Hands.IsChecked==true && voice.Listening);
        StopNarration();
        pausedHands=previouslyListening;
        if(pausedHands) Hands.IsChecked=false;
        try {
            var reader=new SpeechSynthesizer();
            speaking=reader;
            reader.SetOutputToDefaultAudioDevice();
            reader.SpeakCompleted+=(sender,args)=>win.Dispatcher.BeginInvoke(new Action(delegate {
                if(reader!=speaking) return;
                speaking=null;
                reader.Dispose();
                RestoreHands();
            }));
            reader.SpeakAsync(words);
        } catch(Exception e) {
            StopNarration(true);
            Diagnostic("narration",e.GetType().Name);
            Step("Windows narration unavailable. Read the reply on screen.");
        }
    }

    static string Instruction(Plan p)
    {
        switch(p.op) {
            case "click": return "Click inside the ring.";
            case "double": return "Double-click inside the ring.";
            case "right": return "Right-click inside the ring.";
            case "move": return "Move your pointer inside the ring.";
            case "drag": return "Drag from the ring to the dot.";
            case "type": return "Type the text shown below.";
            case "key": return "Press "+p.text+".";
            case "scroll": case "hscroll": return "Scroll inside the ring. "+p;
            default: return p.ToString();
        }
    }

    // Preview owns the decision. Next requests another frame and never grants input.
    async Task<bool> ShowInstruction(string jpeg,Plan plan,string title,CancellationToken token)
    {
        if(mode!="Preview") throw new InvalidOperationException("Choose Preview to start a walkthrough.");
        string instruction=Instruction(plan);
        var pending=Approve(jpeg,plan,title,token);
        var choices=Get<StackPanel>("ChoiceButtons");
        var repeat=new Button { Content="Repeat", Margin=new Thickness(0,0,0,3) };
        repeat.SetResourceReference(Control.BackgroundProperty,"Tile");
        Action present=delegate {
            Get<Image>("Shot").BringIntoView();
            Status(instruction+" Choose Next when ready. Stop ends the walkthrough.");
            SpeakReply(instruction);
        };
        repeat.Click+=delegate {present();};
        bool next=false;
        try {
            Label("Your turn","#E69C0A");
            Btn("Allow").Content="Next";
            Get<TextBlock>("Action").Text=title+"\n"+instruction+(plan.op=="type"?"\n"+plan.text:"");
            choices.Children.Add(repeat);
            choices.Visibility=Visibility.Visible;
            present();
            next=await pending;
            return next;
        } finally {
            choices.Children.Remove(repeat);
            choices.Visibility=Visibility.Collapsed;
            StopNarration(next && !token.IsCancellationRequested);
        }
    }

    static BitmapSource ReadAreaImage(string jpeg)
    {
        using(var data=new MemoryStream(Convert.FromBase64String(jpeg)))
            return BitmapDecoder.Create(data,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];
    }

    // Encode only the selected pixels, without source metadata or the original thumbnail.
    static string EncodeArea(BitmapSource source,Rect selection)
    {
        int x=(int)Math.Ceiling(selection.Left), y=(int)Math.Ceiling(selection.Top);
        int w=(int)selection.Right-x, h=(int)selection.Bottom-y;
        if(w<8 || h<8 || (w==source.PixelWidth && h==source.PixelHeight)) return null;
        var crop=new CroppedBitmap(source,new Int32Rect(x,y,w,h));
        var encoder=new JpegBitmapEncoder {QualityLevel=92};
        encoder.Frames.Add(BitmapFrame.Create(crop));
        using(var buffer=new MemoryStream()) {
            encoder.Save(buffer);
            return Convert.ToBase64String(buffer.ToArray());
        }
    }

    Task<string> PickArea(string jpeg,string destination,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Show();
        var source=ReadAreaImage(jpeg);
        var dialog=new Window {
            Owner=win,Title="Ask about this area",ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterScreen,
            Width=Math.Min(900,SystemParameters.WorkArea.Width*.9),Height=Math.Min(660,SystemParameters.WorkArea.Height*.9),
            Background=(Brush)win.Resources["Surface"],Foreground=(Brush)win.Resources["Ink"],FontSize=14
        };
        foreach(var key in new[]{"Ink","Tile","Surface","Accent","Rule","Muted"}) dialog.Resources[key]=win.Resources[key];
        dialog.Resources[typeof(Button)]=win.Resources[typeof(Button)];
        var body=new DockPanel {Margin=new Thickness(16)};
        dialog.Content=body;
        string prompt="Drag across part of the window. Your selection stays here until you choose Send.";
        var hint=new TextBlock {Text=prompt, TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,0,0,12)};
        DockPanel.SetDock(hint,Dock.Top);
        body.Children.Add(hint);
        var actions=new WrapPanel {HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
        DockPanel.SetDock(actions,Dock.Bottom);
        body.Children.Add(actions);
        var cancel=new Button {Content="Cancel",IsCancel=true};
        var again=new Button {Content="Choose again",Visibility=Visibility.Collapsed,Margin=new Thickness(8,0,8,0)};
        var send=new Button {Content="Send crop",Background=dialog.Foreground,Foreground=dialog.Background,IsEnabled=false};
        actions.Children.Add(cancel);
        actions.Children.Add(again);
        actions.Children.Add(send);
        var picture=new Image {Source=source,Width=source.PixelWidth,Height=source.PixelHeight,Stretch=Stretch.Fill};
        var canvas=new Canvas { Width=source.PixelWidth,Height=source.PixelHeight,Cursor=Cursors.Cross };
        canvas.Children.Add(picture);
        var box=new Border { BorderBrush=(Brush)win.Resources["Accent"],BorderThickness=new Thickness(3),
            Background=new SolidColorBrush(Color.FromArgb(45,236,76,32)),IsHitTestVisible=false };
        canvas.Children.Add(box);
        var view=new Viewbox {Child=canvas};
        body.Children.Add(view);
        Point start=new Point();
        Rect bounds=new Rect(0,0,canvas.Width,canvas.Height);
        Func<Point,Rect> select=point=>Rect.Intersect(new Rect(start,point),bounds);
        string approved=null, candidate=null;
        canvas.MouseLeftButtonDown+=(s,e)=>{
            start=e.GetPosition(canvas);
            box.Visibility=Visibility.Collapsed;
            canvas.CaptureMouse();
        };
        canvas.MouseMove+=(s,e)=>{
            if(!canvas.IsMouseCaptured) return;
            Rect rect=select(e.GetPosition(canvas));
            if(rect.IsEmpty) return;
            Canvas.SetLeft(box,rect.Left); Canvas.SetTop(box,rect.Top);
            box.Width=rect.Width; box.Height=rect.Height; box.Visibility=Visibility.Visible;
        };
        canvas.MouseLeftButtonUp+=(s,e)=>{
            if(!canvas.IsMouseCaptured) return;
            canvas.ReleaseMouseCapture();
            Rect rect=select(e.GetPosition(canvas));
            box.Visibility=Visibility.Collapsed;
            candidate=rect.IsEmpty?null:EncodeArea(source,rect);
            if(candidate==null) {hint.Text="Select a smaller region at least 8 pixels wide and high.";return;}
            view.Child=new Image {Source=ReadAreaImage(candidate)};
            hint.Text="Send this crop and your question to "+destination+"? Check the image for private details.";
            again.Visibility=Visibility.Visible;
            send.IsEnabled=true;
        };
        again.Click+=delegate {
            candidate=null;
            view.Child=canvas;
            send.IsEnabled=false;
            again.Visibility=Visibility.Collapsed;
            hint.Text=prompt;
        };
        send.Click+=delegate {approved=candidate; dialog.DialogResult=true;};
        active.CancelAfter(Timeout.Infinite);
        try {
            using(token.Register(()=>dialog.Dispatcher.BeginInvoke(new Action(delegate {if(dialog.IsVisible) dialog.Close();}))))
                dialog.ShowDialog();
        } finally {active.CancelAfter(TimeSpan.FromMinutes(4));}
        if(approved==null || token.IsCancellationRequested) {
            Status("Area selection cancelled. Nothing sent.");
            return Task.FromResult<string>(null);
        }
        return Task.FromResult(approved);
    }
}
