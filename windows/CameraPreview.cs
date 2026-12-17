using System;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;

// Called on the panel dispatcher. Request only video and take the latest frame
// on demand so a slow UI never accumulates a backlog of camera images.
sealed class CameraPreview : IDisposable
{
    MediaCapture camera = new MediaCapture();
    MediaFrameReader reader;

    public async Task StartAsync(CancellationToken token)
    {
        await camera.InitializeAsync(new MediaCaptureInitializationSettings {
            StreamingCaptureMode=StreamingCaptureMode.Video,
            SharingMode=MediaCaptureSharingMode.SharedReadOnly,
            MemoryPreference=MediaCaptureMemoryPreference.Cpu
        }).AsTask(token);
        token.ThrowIfCancellationRequested();
        var source=camera.FrameSources.Values
            .Where(s=>s.Info.SourceKind==MediaFrameSourceKind.Color &&
                (s.Info.MediaStreamType==MediaStreamType.VideoPreview || s.Info.MediaStreamType==MediaStreamType.VideoRecord))
            .OrderByDescending(s=>s.Info.MediaStreamType==MediaStreamType.VideoPreview).FirstOrDefault();
        if(source==null) throw new InvalidOperationException("Camera has no color video stream.");
        var created=await camera.CreateFrameReaderAsync(source,MediaEncodingSubtypes.Bgra8).AsTask(token);
        if(token.IsCancellationRequested) {
            created.Dispose();
            token.ThrowIfCancellationRequested();
        }
        reader=created;
        if(await reader.StartAsync().AsTask(token)!=MediaFrameReaderStartStatus.Success)
            throw new InvalidOperationException("Camera unavailable.");
    }

    public BitmapSource Read()
    {
        using(var frame=reader.TryAcquireLatestFrame()) {
            if(frame==null || frame.VideoMediaFrame==null) return null;
            using(var bitmap=frame.VideoMediaFrame.SoftwareBitmap) {
                if(bitmap==null) return null;
                int w=bitmap.PixelWidth, h=bitmap.PixelHeight;
                var pixels=new byte[checked(w*h*4)];
                bitmap.CopyToBuffer(pixels.AsBuffer());
                var image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4);
                image.Freeze();
                return image;
            }
        }
    }

    public void Dispose()
    {
        var frames=reader;
        var capture=camera;
        reader=null;
        camera=null;
        try { if(frames!=null) frames.Dispose(); }
        finally { if(capture!=null) capture.Dispose(); }
    }
}
