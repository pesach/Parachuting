using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

partial class Program
{
    Func<bool> MediaConflict;
    CancellationTokenSource mediaSession;
    CameraPreview mediaCamera;
    long streamWindow, snapshotWindow;
    object streamOwner, snapshotOwner;
    string streamJpeg, MediaSnapshotSource;
    TextBlock mediaState;
    StackPanel mediaControls;
    UniformGrid mediaStart;
    Image mediaPreview;
    Button mediaReview;
    TextBox mediaQuestion;
    bool MediaActive { get { return mediaSession!=null; } }
    bool ScreenStreaming { get { return MediaActive && streamWindow!=0; } }

    void BindLiveMedia(StackPanel host)
    {
        if(review) return;
        host.Children.Add(new TextBlock {Text="Live view",FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,10,0,4)});
        mediaState=new TextBlock {TextWrapping=TextWrapping.Wrap,FontSize=13,Margin=new Thickness(0,0,0,6)};
        mediaState.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        host.Children.Add(mediaState);
        mediaStart=new UniformGrid {Columns=2};
        host.Children.Add(mediaStart);
        var window=new Button {Content="Stream window",Margin=new Thickness(0,0,3,0)};
        var camera=new Button {Content="Start camera",Margin=new Thickness(3,0,0,0)};
        foreach(var b in new[]{window,camera}) {
            b.SetResourceReference(Button.BackgroundProperty,"Tile");
            mediaStart.Children.Add(b);
        }
        mediaControls=new StackPanel();
        host.Children.Add(mediaControls);
        var stop=new Button {Content="Stop live view",FontWeight=FontWeights.SemiBold};
        stop.SetResourceReference(Button.ForegroundProperty,"Danger");
        stop.SetResourceReference(Button.BorderBrushProperty,"Rule");
        mediaControls.Children.Add(stop);
        mediaPreview=new Image {Height=150,Stretch=Stretch.Uniform,Margin=new Thickness(0,6,0,6)};
        mediaControls.Children.Add(mediaPreview);
        mediaControls.Children.Add(new TextBlock {Text="Ask about one frame",FontSize=13,Margin=new Thickness(0,0,0,4)});
        mediaQuestion=new TextBox {MaxLength=1000};
        AutomationProperties.SetName(mediaQuestion,"Question about this frame");
        mediaControls.Children.Add(mediaQuestion);
        mediaReview=new Button {Content="Review snapshot",Margin=new Thickness(0,4,0,0)};
        mediaReview.SetResourceReference(Button.BackgroundProperty,"Tile");
        mediaControls.Children.Add(mediaReview);
        window.Click+=async delegate {await StartLiveMedia(false);};
        camera.Click+=async delegate {await StartLiveMedia(true);};
        stop.Click+=delegate {StopLiveMedia();};
        mediaReview.Click+=async delegate {await ReviewMedia();};
        mediaQuestion.TextChanged+=delegate {UpdateMediaReview();};
        Target.SelectionChanged+=delegate {if(ScreenStreaming) StopLiveMedia();};
        host.IsVisibleChanged+=delegate {if(!host.IsVisible && mediaCamera!=null) StopLiveMedia();};
        win.StateChanged+=delegate {if(win.WindowState==WindowState.Minimized && mediaCamera!=null) StopLiveMedia();};
        RefreshStreamIndicator();
    }

    void RefreshStreamIndicator()
    {
        if(mediaState==null) return;
        Btn("AnalyzeStream").Visibility=ScreenStreaming?Visibility.Visible:Visibility.Collapsed;
        mediaStart.Visibility=MediaActive?Visibility.Collapsed:Visibility.Visible;
        mediaControls.Visibility=MediaActive?Visibility.Visible:Visibility.Collapsed;
        if(!MediaActive) {
            mediaState.Text="Preview the selected window or your camera locally. Review a snapshot before sharing it.";
            return;
        }
        string label=ScreenStreaming?(SharingStream?"Sharing window with model":"Window live locally"):"Camera live locally";
        LiveIndicator(label);
        mediaState.Text=mediaPreview.Source==null?(ScreenStreaming?"Opening selected window…":"Opening camera…"):
            label+(ScreenStreaming?" • Stays on in the tray.":" • Closes when you leave this view.");
    }

    void UpdateMediaReview()
    {
        mediaReview.IsEnabled=MediaActive && mediaPreview.Source!=null && !String.IsNullOrWhiteSpace(mediaQuestion.Text);
    }

    void StopLiveMedia()
    {
        if(!MediaActive) return;
        bool screen=ScreenStreaming;
        var session=mediaSession;
        mediaSession=null;
        streamWindow=0;
        streamOwner=null;
        streamJpeg=null;
        mediaPreview.Source=null;
        mediaQuestion.Clear();
        LiveIndicator("");
        if(screen) EndStreamAnalysis();
        RefreshStreamIndicator();
        var camera=mediaCamera;
        mediaCamera=null;
        try { session.Cancel(); }
        finally {
            try { if(camera!=null) camera.Dispose(); }
            catch(Exception) {mediaState.Text="Windows could not close the camera. Quit Parachuting to release it.";}
        }
    }

    bool MediaBusy()
    {
        return review || closing || active!=null || recording!=null || voice.Listening || voice.Transcribing ||
            MediaSnapshotSource!=null || MediaConflict();
    }

    static BitmapSource WindowImage(string jpeg)
    {
        using(var bytes=new MemoryStream(Convert.FromBase64String(jpeg))) {
            var image=new BitmapImage();
            image.BeginInit();
            image.CacheOption=BitmapCacheOption.OnLoad;
            image.DecodePixelWidth=640;
            image.StreamSource=bytes;
            image.EndInit();
            image.Freeze();
            return image;
        }
    }

    async Task StartLiveMedia(bool camera)
    {
        if(MediaActive) return;
        MediaAnswer.Text="";
        if(MediaBusy()) {mediaState.Text="Finish the current request before starting a live view.";return;}
        if(!camera && Target.SelectedValue==null) {mediaState.Text="Choose a window above first.";return;}
        using(var session=new CancellationTokenSource()) {
            var token=session.Token;
            mediaSession=session;
            try {
                if(!camera) {
                    streamWindow=(long)Target.SelectedValue;
                    streamOwner=Desktop.Identity(streamWindow);
                }
                RefreshStreamIndicator();
                UpdateMediaReview();
                if(camera) {
                    mediaCamera=new CameraPreview();
                    using(var startup=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                        startup.CancelAfter(TimeSpan.FromSeconds(12));
                        await mediaCamera.StartAsync(startup.Token);
                    }
                }
                var age=Stopwatch.StartNew();
                while(session==mediaSession) {
                    if(MediaBusy()) {StopLiveMedia();return;}
                    BitmapSource image;
                    if(camera) {
                        image=mediaCamera.Read();
                        if(image==null && age.Elapsed.TotalSeconds>8) throw new TimeoutException();
                    } else {
                        long hwnd=streamWindow;
                        object owner=streamOwner;
                        string jpeg=null;
                        image=await Task.Run(delegate {
                            if(!ReferenceEquals(owner,Desktop.Identity(hwnd))) throw new InvalidOperationException();
                            jpeg=Desktop.CapturePreview(hwnd);
                            return WindowImage(jpeg);
                        },token);
                        if(session!=mediaSession) return;
                        if(MediaBusy() || !ReferenceEquals(owner,Desktop.Identity(hwnd))) throw new InvalidOperationException();
                        streamJpeg=jpeg;
                    }
                    if(image!=null) {
                        age.Restart();
                        bool first=mediaPreview.Source==null;
                        mediaPreview.Source=image;
                        if(first) {
                            UpdateMediaReview();
                            RefreshStreamIndicator();
                        }
                        if(!camera) OnStreamFrame(streamJpeg);
                    }
                    await Task.Delay(camera?200:500,token);
                }
            } catch(Exception) {
                if(session!=mediaSession) return;
                StopLiveMedia();
                mediaState.Text=camera?"Camera unavailable. Check camera access in Windows Settings or close other camera apps.":
                    "Window stream stopped. Check that the window is available and allowed, then select it again.";
                Status(mediaState.Text);
            }
        }
    }

    bool MediaSnapshotValid()
    {
        if(MediaSnapshotSource==null) return false;
        if(snapshotWindow==0) return true;
        try {return Equals(Target.SelectedValue,snapshotWindow) && ReferenceEquals(snapshotOwner,Desktop.Identity(snapshotWindow));}
        catch(Exception) {return false;}
    }

    async Task ReviewMedia()
    {
        if(!MediaActive || MediaBusy() || !mediaReview.IsEnabled) return;
        string question=mediaQuestion.Text.Trim();
        MediaSnapshotSource=ScreenStreaming?"selected window":"camera";
        snapshotWindow=streamWindow;
        snapshotOwner=streamOwner;
        try {
            string jpeg=streamJpeg;
            if(!ScreenStreaming) {
                var encoder=new JpegBitmapEncoder {QualityLevel=85};
                encoder.Frames.Add(BitmapFrame.Create((BitmapSource)mediaPreview.Source));
                using(var output=new MemoryStream()) {
                    encoder.Save(output);
                    jpeg=Convert.ToBase64String(output.ToArray());
                }
            }
            StopLiveMedia();
            if(!MediaSnapshotValid()) {Status("Window changed. Review a new snapshot.");return;}
            await AskMedia(jpeg,question);
        } catch(Exception) {
            StopLiveMedia();
            Status("Could not review that snapshot. Start live view again.");
        } finally {
            MediaSnapshotSource=null;
            snapshotOwner=null;
            snapshotWindow=0;
        }
    }
}
