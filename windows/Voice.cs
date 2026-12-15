using System;
using System.Speech.Recognition;
using System.Text;
using System.Windows.Threading;

/// <summary>
/// Local Windows dictation. Construct and control on the WPF UI thread.
/// No input device opens until Start. Both callbacks run on the UI dispatcher.
/// </summary>
public sealed class Voice : IDisposable
{
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    private readonly Action<string> transcript;
    private readonly Action<string> status;
    private SpeechRecognitionEngine engine;
    private bool continuous;
    private bool finishing;
    private bool disposed;

    public Voice(Action<string> transcript, Action<string> status)
    {
        if (transcript == null) throw new ArgumentNullException("transcript");
        if (status == null) throw new ArgumentNullException("status");
        this.transcript = transcript;
        this.status = status;
    }

    public bool Listening { get { return engine != null && !finishing; } }

    // A new engine per recording lets Stop invalidate even queued recognizer callbacks.
    private void Post(SpeechRecognitionEngine source, Action callback)
    {
        ui.BeginInvoke(new Action(delegate {
            if (source == engine) callback();
        }));
    }

    /// <summary>
    /// Starts the default microphone. Hands-free emits one transcript per phrase.
    /// Repeated starts while recording are ignored. Starting during finalization
    /// discards the previous recording. Setup failures go to the status callback.
    /// </summary>
    public void Start(bool handsFree)
    {
        ui.VerifyAccess();
        if (disposed) throw new ObjectDisposedException("Voice");
        if (Listening) return;
        Close();
        continuous = handsFree;
        var words = new StringBuilder();
        string failure = "Install Windows speech recognition for your language or type a request.";
        try
        {
            var source = new SpeechRecognitionEngine();
            engine = source;
            source.LoadGrammar(new DictationGrammar());
            source.SpeechRecognized += delegate(object sender, SpeechRecognizedEventArgs e) {
                string phrase = e.Result.Text.Trim();
                if (phrase.Length == 0) return;
                Post(source, delegate {
                    if (continuous) transcript(phrase);
                    else
                    {
                        if (words.Length != 0) words.Append(' ');
                        words.Append(phrase);
                    }
                });
            };
            source.RecognizeCompleted += delegate(object sender, RecognizeCompletedEventArgs e) {
                Post(source, delegate {
                    // SAPI marks a normal RecognizeAsyncStop as cancelled too.
                    // An explicit Stop detaches this engine, so Post ignores its completion.
                    bool deliver = finishing && e.Error == null;
                    Close();
                    if (!deliver) status("Listening stopped. Check your microphone and try again.");
                    else if (words.Length == 0) status("No speech recognized. Hold to try again.");
                    else
                    {
                        status("Microphone off");
                        if (!disposed && engine == null) transcript(words.ToString());
                    }
                });
            };

            failure = "Cannot listen. Check the default microphone and Windows microphone access.";
            source.SetInputToDefaultAudioDevice();
            source.RecognizeAsync(RecognizeMode.Multiple);
        }
        catch (Exception)
        {
            Close(false);
            status(failure);
            return;
        }
        status(handsFree ? "Hands-free listening" : "Listening until you release");
    }

    /// <summary>Finalize held speech as one request. Hands-free continues until Stop.</summary>
    public void Release()
    {
        ui.VerifyAccess();
        if (!Listening || continuous) return;
        finishing = true;
        try { engine.RecognizeAsyncStop(); }
        catch (Exception)
        {
            Close();
            status("Speech recognition interrupted. Hold to try again.");
            return;
        }
        status("Finishing dictation");
    }

    /// <summary>Discard all pending speech, including a request awaiting finalization.</summary>
    public void Stop()
    {
        ui.VerifyAccess();
        if (engine == null) return;
        Close();
        status("Microphone off");
    }

    private void Close(bool cancel = true)
    {
        var source = engine;
        engine = null;
        finishing = false;
        if (source == null) return;
        try { if (cancel) source.RecognizeAsyncCancel(); }
        catch (InvalidOperationException) { /* Recognition already ended. */ }
        finally { source.Dispose(); }
    }

    public void Dispose()
    {
        ui.VerifyAccess();
        disposed = true;
        Close();
    }
}
