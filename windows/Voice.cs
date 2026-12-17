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

    /// <summary>Microphone level on the UI thread (0–100), or -1 when listening ends.</summary>
    public event Action<int> InputLevel;
    void ReportLevel(int level)
    {
        var update=InputLevel;
        if (update != null) update(level);
    }
    // These notifications are local to live dictation. Never send file audio or
    // partial speech through the normal request or task queue.
    internal event Action<string> Hypothesis;
    internal event Action RecordingStarted;
    internal event Action Submitted;
    internal event Action NoFinalSpeech;
    internal event Action<string> FallbackDraft;
    // Keep free dictation loaded. Exact button phrases give Windows a second
    // grammar for names it would otherwise hear as unrelated words.
    internal void HintButtons(string[] names)
    {
        ui.VerifyAccess();
        if(!Listening || names.Length==0 || engine.RecognizerInfo.Culture.TwoLetterISOLanguageName!="en") return;
        var phrase=new GrammarBuilder {Culture=engine.RecognizerInfo.Culture};
        phrase.Append(new Choices("click","press"));
        phrase.Append("the",0,1);
        phrase.Append(new Choices(names));
        phrase.Append("button",0,1);
        var grammar=new Grammar(phrase) {Priority=1};
        engine.LoadGrammarAsync(grammar);
    }
    void Submit(string phrase)
    {
        transcript(phrase);
        var submitted=Submitted;
        if(submitted!=null) submitted();
    }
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

    public bool Listening { get { return engine != null && !finishing && !readingFile; } }
    public bool Transcribing { get { return readingFile || finishing; } }
    private bool readingFile;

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
        Begin(handsFree, null);
    }

    /// <summary>Read a local WAV through the installed recognizer. Emits one transcript at EOF.
    /// Stop cancels without submitting. Rejects concurrent recording and UNC paths.</summary>
    public void TranscribeFile(string path)
    {
        ui.VerifyAccess();
        if (String.IsNullOrWhiteSpace(path) || path.Length < 4 || path[1] != ':' ||
            (path[2] != '\\' && path[2] != '/') ||
            !String.Equals(System.IO.Path.GetExtension(path), ".wav", StringComparison.OrdinalIgnoreCase))
        {
            status("Choose a local WAV file.");
            return;
        }
        Begin(false, path);
    }

    private void Begin(bool handsFree, string file)
    {
        ui.VerifyAccess();
        if (disposed) throw new ObjectDisposedException("Voice");
        if (readingFile || (file != null && engine != null))
        {
            status("Stop the current audio session first.");
            return;
        }
        if (Listening) return;
        Close();
        continuous = handsFree;
        readingFile = file != null;
        var words = new StringBuilder();
        string lastHypothesis = "";
        string rejectedPhrase = "";
        string failure = "Install Windows speech recognition for your language or type a request.";
        try
        {
            var source = new SpeechRecognitionEngine();
            engine = source;
            source.LoadGrammar(new DictationGrammar());
            try {
                source.EndSilenceTimeout = TimeSpan.FromMilliseconds(350);
                source.EndSilenceTimeoutAmbiguous = TimeSpan.FromMilliseconds(550);
            } catch (Exception) { /* Keep engine defaults if unsupported. */ }
            source.SpeechRecognized += delegate(object sender, SpeechRecognizedEventArgs e) {
                string phrase = e.Result.Text.Trim();
                if (phrase.Length == 0) return;
                Post(source, delegate {
                    lastHypothesis = "";
                    rejectedPhrase = "";
                    if (continuous) Submit(phrase);
                    else
                    {
                        if (words.Length != 0) words.Append(' ');
                        words.Append(phrase);
                        var update=Hypothesis;
                        if(Listening && update!=null) update(words.ToString());
                    }
                });
            };
            source.SpeechRecognitionRejected += delegate(object sender, SpeechRecognitionRejectedEventArgs e) {
                string rejected = e.Result != null ? e.Result.Text.Trim() : "";
                if (rejected.Length == 0) return;
                Post(source, delegate { rejectedPhrase = rejected; });
            };
            source.RecognizeCompleted += delegate(object sender, RecognizeCompletedEventArgs e) {
                Post(source, delegate {
                    // SAPI marks a normal RecognizeAsyncStop as cancelled too.
                    // An explicit Stop detaches this engine, so Post ignores its completion.
                    bool deliver = (finishing || (readingFile && !e.Cancelled)) && e.Error == null;
                    bool fromFile = readingFile;
                    string fallback = rejectedPhrase.Length != 0 ? rejectedPhrase : lastHypothesis;
                    Close();
                    if (!deliver) status(fromFile ? "Could not read the WAV file." : "Listening stopped. Check your microphone and try again.");
                    else if (words.Length == 0) {
                        if (!fromFile && !continuous && fallback.Length != 0) {
                            var draft = FallbackDraft;
                            if (draft != null) draft(fallback);
                            var missing = NoFinalSpeech;
                            if (missing != null) missing();
                        } else {
                            status(fromFile ? "No speech recognized in this file." : "No speech recognized. Hold the mic to retry or change the default input in Settings.");
                            var missing = NoFinalSpeech;
                            if (!fromFile && missing != null) missing();
                        }
                    }
                    else
                    {
                        status("Microphone off");
                        if (!disposed && engine == null) {
                            if(fromFile) transcript(words.ToString());
                            else Submit(words.ToString());
                        }
                    }
                });
            };

            failure = "Cannot listen. Check the default microphone and Windows microphone access.";
            if (readingFile)
            {
                failure = "Choose a readable PCM WAV file.";
                source.SetInputToWaveFile(file);
            }
            else
            {
                var started=RecordingStarted;
                if(started!=null) started();
                source.SpeechHypothesized += delegate(object sender, SpeechHypothesizedEventArgs e) {
                    string partial=e.Result.Text.Trim();
                    if (partial.Length == 0) return;
                    Post(source, delegate {
                        lastHypothesis = partial;
                        var update=Hypothesis;
                        if(Listening && update!=null) update(partial);
                    });
                };
                source.AudioLevelUpdated += delegate(object sender, AudioLevelUpdatedEventArgs e) {
                    Post(source, delegate { if (Listening) ReportLevel(e.AudioLevel); });
                };
                source.SetInputToDefaultAudioDevice();
            }
            source.RecognizeAsync(RecognizeMode.Multiple);
        }
        catch (Exception)
        {
            Close(false);
            status(failure);
            return;
        }
        status(readingFile ? "Transcribing WAV file" : handsFree ? "Hands-free listening" : "Listening until you release");
    }

    /// <summary>Finalize held speech as one request. Hands-free continues until Stop.</summary>
    public void Release()
    {
        ui.VerifyAccess();
        if (!Listening || continuous) return;
        finishing = true;
        ReportLevel(-1);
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
        if (source != null && !readingFile) ReportLevel(-1);
        finishing = false;
        readingFile = false;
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
