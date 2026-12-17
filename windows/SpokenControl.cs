using System;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Speech.Recognition;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

partial class Program
{
    readonly CheckBox prepareButtons=new CheckBox {Content="Find buttons while I speak"};
    readonly CheckBox spokenApproval=new CheckBox {Content="Approve actions by voice"};
    readonly TextBlock spokenPrompt=new TextBlock {
        Visibility=Visibility.Collapsed,TextWrapping=TextWrapping.Wrap,
        FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,4,0,10)
    };
    Func<bool> spokenBlocked;
    SpeechRecognitionEngine challengeEngine;
    readonly DispatcherTimer challengeTimeout=new DispatcherTimer {Interval=TimeSpan.FromSeconds(20)};
    readonly DispatcherTimer draftTimeout=new DispatcherTimer {Interval=TimeSpan.FromSeconds(18)};
    bool preparing;
    bool SpokenBusy {get {return preparing || challengeEngine!=null;}}

    static void AddSpeechOption(StackPanel host,CheckBox option,string hint)
    {
        host.Children.Add(option);
        var note=new TextBlock {Text=hint,TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(0,4,0,10)};
        note.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        host.Children.Add(note);
    }

    void BindSpokenControl(StackPanel host,Func<bool> blocked)
    {
        spokenBlocked=blocked;
        if(review) return;
        AddSpeechOption(host,prepareButtons,
            "Windows speech can check button names locally as you talk. Input still waits for your full request and approval.");
        AddSpeechOption(host,spokenApproval,
            "For this session, Drive and Background can use the default mic for 20 seconds per step. Anyone who reads the code aloud can approve. Requires English Windows speech and turns off hands-free.");
        var panel=Get<StackPanel>("Review");
        panel.Children.Insert(panel.Children.IndexOf(Btn("Allow")),spokenPrompt);
        bool usedFallback=false;
        voice.RecordingStarted+=delegate { usedFallback=false; DiscardDraft(); PrepareButton(null); };
        voice.Hypothesis+=PrepareButton;
        voice.FallbackDraft+=delegate(string text) {
            if(active!=null || review) return;
            usedFallback=true;
            Request.Text=text;
            Status(draft!=null && draft.Matched
                ?"Found button \""+draft.Name+"\". Windows did not confirm the ending — review the draft and press Run."
                :"Windows speech did not confirm the ending — review the draft and press Run.");
        };
        voice.NoFinalSpeech+=delegate {
            if(!usedFallback && draft!=null && draft.Matched)
                Status("Found a button while you spoke, but Windows did not confirm the full request. Nothing was sent. Please try again or type it.");
            usedFallback=false;
            DiscardDraft();
        };
        voice.Submitted+=delegate {
            // Heard starts a task synchronously. Never transfer a draft to
            // another request, including a queued task or a later typed one.
            if(draft==null || draft.Owner!=null) return;
            if(active==null) DiscardDraft();
            else draft.Owner=active;
        };
        prepareButtons.Unchecked+=delegate {DiscardDraft();};
        Target.SelectionChanged+=delegate {DiscardDraft();};
        draftTimeout.Tick+=delegate {DiscardDraft();};
        challengeTimeout.Tick+=delegate {CloseChallenge("Voice approval expired. Use Approve once or Stop.");};
        spokenApproval.Unchecked+=delegate {EndSpokenApproval();};
        win.Deactivated+=delegate {
            if(challengeEngine!=null) CloseChallenge("Voice approval ended when the panel lost focus. Review this step again.");
        };
    }

    sealed class ButtonDraft
    {
        internal long Window;
        internal object Identity;
        internal CancellationTokenSource Owner;
        internal string Name;
        internal string[] Buttons;
        internal int X,Y;
        internal bool Matched;
    }
    ButtonDraft draft;

    void DiscardDraft()
    {
        draftTimeout.Stop();
        draft=null;
    }

    // Read only bounded, visible button labels. No screenshot, planner,
    // transcript, or input is produced by a hypothesis.
    async void PrepareButton(string phrase)
    {
        if(active!=null || closing || review || Guiding || recording!=null || Narrating ||
           prepareButtons.IsChecked!=true || spokenBlocked() || Target.SelectedValue==null ||
           (mode=="Preview" && AreaOnly)) return;
        if(draft!=null && draft.Owner!=null) DiscardDraft();
        var match=Regex.Match((phrase??"").Trim(),@"\A(?i:click|press)\s+(?i:the\s+)?([^.\r\n]{1,80}?)(?:\s+(?i:button))?[.!]?\z");
        if(phrase!=null && !match.Success) {
            if(draft!=null) {draft.Name="";draft.Matched=false;}
            return;
        }
        var name=match.Groups[1].Value.Trim().Trim('"');
        if(draft==null) {
            if(preparing) return;
            var current=new ButtonDraft {Window=(long)Target.SelectedValue,Name=name};
            draft=current;
            draftTimeout.Start();
            preparing=true;
            try {
                current.Identity=Desktop.Identity(current.Window);
                string labels=await Task.Run(()=>Desktop.Inspect(current.Window,true));
                if(draft!=current || closing || spokenBlocked()) return;
                current.Buttons=labels.Split('\n');
                if(phrase==null && voice.Listening) {
                    var names=current.Buttons.Select(row=>Regex.Match(row,@"\(\d+,\d+\) ([a-zA-Z0-9][a-zA-Z0-9 ]{0,49})$"))
                        .Where(m=>m.Success).Select(m=>m.Groups[1].Value.Trim())
                        .Distinct(StringComparer.OrdinalIgnoreCase).Take(64).ToArray();
                    voice.HintButtons(names);
                }
            } catch(Exception) {
                // This optional read may race a closing or excluded window.
                // A final request always uses the ordinary validation path.
                if(draft==current) DiscardDraft();
                return;
            } finally {preparing=false;}
        } else draft.Name=name;
        if(draft.Buttons==null || draft.Name.Length==0) return;
        draft.Matched=false;
        foreach(var row in draft.Buttons) {
            var item=Regex.Match(row,@"\((\d+),(\d+)\) (.+)$");
            if(!item.Success || !String.Equals(item.Groups[3].Value.Trim(),draft.Name,StringComparison.OrdinalIgnoreCase)) continue;
            if(draft.Matched) {draft.Matched=false;break;}
            draft.Matched=Int32.TryParse(item.Groups[1].Value,out draft.X) && Int32.TryParse(item.Groups[2].Value,out draft.Y);
        }
        if((voice.Listening || (recording!=null && !finishingSpeech)) && active==null)
            Status(draft.Matched?"Button found locally. Finish speaking to review.":"Listening for a button name…");
    }

    async Task<int[]> ResolveSpokenButton(long hwnd,string name,CancellationToken token,bool strict)
    {
        var candidate=draft;
        DiscardDraft();
        bool check=candidate!=null && candidate.Matched && candidate.Owner==active && candidate.Window==hwnd &&
            String.Equals(candidate.Name,name,StringComparison.OrdinalIgnoreCase);
        var point=await Task.Run(()=>Desktop.NamedButton(hwnd,name,token,strict),token);
        token.ThrowIfCancellationRequested();
        // Inspect rounds centers, NamedButton floors them. A changed target
        // must not quietly fall back to sharing the window with a provider.
        if(check) {
            if(point==null || candidate.Identity!=Desktop.Identity(hwnd) ||
               Math.Abs(point[0]-candidate.X)>1 || Math.Abs(point[1]-candidate.Y)>1)
                throw new InvalidOperationException("Button changed while you spoke. Review a fresh request.");
            Step("Confirmed early button match");
        }
        return point;
    }

    static readonly string[] digits={"zero","one","two","three","four","five","six","seven","eight","nine"};

    static string NewChallenge()
    {
        var code=new string[6];
        var sample=new byte[1];
        using(var random=RandomNumberGenerator.Create()) {
            for(int i=0;i<code.Length;i++) {
                do {random.GetBytes(sample);} while(sample[0]>=250);
                code[i]=digits[sample[0]%10];
            }
        }
        return "approve "+String.Join(" ",code);
    }

    static SpeechRecognitionEngine ApprovalRecognizer()
    {
        var english=SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault(r=>r.Culture.TwoLetterISOLanguageName=="en");
        if(english==null) throw new InvalidOperationException();
        var engine=new SpeechRecognitionEngine(english);
        try {
            // Recognize all possible codes. Loading only the expected phrase
            // could force unrelated sounds to match it.
            var command=new GrammarBuilder {Culture=english.Culture};
            command.Append("approve");
            for(int i=0;i<6;i++) command.Append(new Choices(digits));
            engine.LoadGrammar(new Grammar(command));
            var stop=new GrammarBuilder {Culture=english.Culture};
            stop.Append(new Choices("stop","cancel"));
            engine.LoadGrammar(new Grammar(stop));
            return engine;
        } catch {engine.Dispose();throw;}
    }

    void BeginSpokenApproval(CancellationToken token)
    {
        if(review || closing || spokenApproval.IsChecked!=true || !win.IsActive || spokenBlocked() ||
           token.IsCancellationRequested || (mode!="Drive" && mode!="Background") ||
           recording!=null || voice.Transcribing || Narrating || approval==null) return;
        // Do not restart dictation automatically: late speech from a manual
        // approval or timeout must never enter the normal task queue.
        Hands.IsChecked=false;
        voice.Stop();
        var pending=approval;
        try {
            var source=ApprovalRecognizer();
            challengeEngine=source;
            var phrase=NewChallenge();
            var age=Stopwatch.StartNew();
            source.RecognizeCompleted+=delegate(object sender,RecognizeCompletedEventArgs e) {
                var result=e.Error==null && !e.Cancelled?e.Result:null;
                win.Dispatcher.BeginInvoke(new Action(delegate {
                    if(challengeEngine!=source || pending!=approval || pending.Task.IsCompleted) return;
                    if(closing || !win.IsActive || !win.IsVisible || token.IsCancellationRequested ||
                       age.Elapsed>=challengeTimeout.Interval || spokenApproval.IsChecked!=true || spokenBlocked()) {
                        EndSpokenApproval();
                        return;
                    }
                    if(result!=null && (result.Text=="stop" || result.Text=="cancel")) {Cancel();return;}
                    if(result==null || !(result.Confidence>=0.90f) || result.Words.Count!=7 ||
                       !String.Equals(String.Join(" ",result.Words.Select(w=>w.Text)),phrase,StringComparison.OrdinalIgnoreCase)) {
                        CloseChallenge("Voice approval failed. Use Approve once or Stop.");
                        return;
                    }
                    EndSpokenApproval();
                    pending.TrySetResult(true);
                }));
            };
            source.InitialSilenceTimeout=challengeTimeout.Interval;
            source.SetInputToDefaultAudioDevice();
            source.RecognizeAsync(RecognizeMode.Single);
            challengeTimeout.Start();
            spokenPrompt.Text="Mic on for 20 seconds. Say “"+phrase+"” or “stop”.";
            spokenPrompt.Visibility=Visibility.Visible;
        } catch(Exception) {
            CloseChallenge("Voice approval unavailable. Check Windows English speech and microphone access, or approve manually.");
        }
    }

    void CloseChallenge(string notice)
    {
        challengeTimeout.Stop();
        var engine=challengeEngine;
        challengeEngine=null;
        spokenPrompt.Text=notice;
        spokenPrompt.Visibility=notice.Length==0?Visibility.Collapsed:Visibility.Visible;
        if(engine==null) return;
        try {engine.RecognizeAsyncCancel();}
        catch(InvalidOperationException) { /* Already completed. */ }
        finally {engine.Dispose();}
    }

    void EndSpokenApproval()
    {
        CloseChallenge("");
    }

    void StopSpokenControl()
    {
        DiscardDraft();
        EndSpokenApproval();
    }
}
