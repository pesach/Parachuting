using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

partial class Program
{
    public class Microphone {
        public int index {get;set;}
        public string name {get;set;}
        public string endpoint {get;set;}
        public bool isDefault {get;set;}
    }
    public class AudioReply {
        public Microphone[] devices {get;set;}
        public bool ready {get;set;}
        public bool full {get;set;}
        public bool confirm {get;set;}
        public bool quiet {get;set;}
        public int? level {get;set;}
        public bool installed {get;set;}
        public int? progress {get;set;}
        public string partial {get;set;}
        public string text {get;set;}
        public string error {get;set;}
    }
    static readonly string[] SpeechSpecs={
        "windows","parakeet:v3","canary:180m-flash","whisper:small","whisper:turbo",
        "openai:gpt-4o-mini-transcribe","gemini:gemini-3.5-flash-lite","deepseek:asr"
    };
    string SpeechSpec {get {return SpeechSpecs[Math.Max(0,Get<ComboBox>("SpeechEngine").SelectedIndex)];}}
    string SpeechVendor {get {return SpeechSpec.Split(':')[0];}}
    Process recording;
    bool heldSpeech, finishingSpeech, downloadingSpeech;

    void ShowInputLevel(int level)
    {
        var meter=Get<TextBlock>("InputLevel");
        meter.Visibility=level<0?Visibility.Collapsed:Visibility.Visible;
        meter.Text=level<0?"":level==0?"Microphone · No signal":
            level<20?"Microphone · Quiet":"Microphone · Sound detected";
    }
    void BindSpeech()
    {
        voice.InputLevel+=ShowInputLevel;
        var picker=Get<ComboBox>("SpeechEngine");
        picker.ItemsSource=new[]{"Windows · built in","Parakeet v3 · offline","Canary Flash · offline",
            "Whisper Small · offline","Whisper Turbo · offline","OpenAI · cloud","Gemini · cloud","DeepSeek · cloud"};
        var box=Get<PasswordBox>("SpeechSecret");
        var feedback=Get<TextBlock>("SpeechKeyStatus");
        picker.SelectionChanged+=delegate {
            box.Clear();
            bool native=SpeechSpec=="windows";
            string env=Credentials.EnvName(SpeechVendor);
            bool cloud=env!=null;
            string title=(string)picker.SelectedItem;
            Btn("Talk").ToolTip="Hold to talk · "+title;
            Btn("Devices").Content=native?"Change microphone in Windows":"Choose a different microphone";
            if(native) Get<StackPanel>("Dictation").Visibility=Visibility.Collapsed;
            Get<StackPanel>("SpeechKey").Visibility=cloud?Visibility.Visible:Visibility.Collapsed;
            var download=Btn("DownloadSpeech");
            download.Visibility=native || cloud?Visibility.Collapsed:Visibility.Visible;
            if(!native && !cloud)
                download.Content="Download or verify · "+new[]{"","670 MB","582 MB","250 MB","1.09 GB"}[picker.SelectedIndex];
            if(cloud) {
                feedback.Text=KeyStatusText(SpeechVendor);
                Btn("RemoveSpeechKey").IsEnabled=Credentials.Source(env)=="credential";
            }
            Get<TextBlock>("SpeechHint").Text=native?"Uses the Windows default microphone. No key or download.":
                (cloud?"Confirm each upload to "+title.Split(' ')[0]+". Charges may apply. ":
                  "Download once. Audio stays on this PC. "+(SpeechVendor=="canary"?"Uses Windows language or English. ":""))+
                "Hold the mic, then review the text before Run. Hands-free and WAV files use Windows speech.";
        };
        picker.SelectedIndex=WhisperSmallReady()?Array.IndexOf(SpeechSpecs,"whisper:small"):0;
        Btn("DownloadSpeech").Click+=delegate {Dictate("install",false);};
        Btn("Devices").Click+=delegate {
            if(SpeechSpec!="windows") {Dictate("devices",false);return;}
            if(voice.Listening) {Status("Stop listening before changing the microphone.");return;}
            try {Process.Start(new ProcessStartInfo("ms-settings:sound") {UseShellExecute=true});}
            catch(System.ComponentModel.Win32Exception) {Status("Open Windows Settings → System → Sound and choose an input device.");}
        };
        Btn("SaveSpeechKey").Click+=delegate {SaveProviderKey(SpeechVendor,box,feedback);};
        Btn("RemoveSpeechKey").Click+=delegate {RemoveProviderKey(SpeechVendor,box,feedback);};
    }
    static bool WhisperSmallReady()
    {
        if(!File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"runtime\python.exe"))) return false;
        string localAppData=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if(String.IsNullOrEmpty(localAppData)) return false;
        string dir=Path.Combine(localAppData,"Parachuting","models","whisper-small-quantized");
        foreach(string name in new[]{"config.json","vocab.json","added_tokens.json","encoder_model_quantized.onnx","decoder_model_merged_quantized.onnx"})
            if(!File.Exists(Path.Combine(dir,name))) return false;
        return true;
    }
    void StartSpeech()
    {
        if(LiveBusy || recording!=null) return;
        StopNarration();
        if(SpeechSpec=="windows") voice.Start(false);
        else Dictate("record",true);
    }
    void ReleaseSpeech()
    {
        if(heldSpeech) FinishSpeech();
        else voice.Release();
    }
    void FinishSpeech()
    {
        if(recording==null || finishingSpeech) return;
        finishingSpeech=true;
        ShowInputLevel(-1);
        Btn("Record").IsEnabled=false;
        Status(Credentials.EnvName(SpeechVendor)==null?"Transcribing on this PC…":"Finishing recording…");
        try {recording.StandardInput.WriteLine("finish");}
        catch(IOException) {StopRecording();Status("Recording ended. Try again.");}
    }
    void StopRecording()
    {
        var current=recording;
        recording=null;
        heldSpeech=false;
        if(current==null) return;
        ShowInputLevel(-1);
        // Closing the pipe lets the installer discard its partial file on the next chunk.
        try {
            if(downloadingSpeech) current.StandardInput.Close();
            else if(!current.HasExited) current.Kill();
        }
        catch(IOException) {}
        catch(InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {}
    }
    void SpeechBusy(bool busy)
    {
        foreach(string name in new[]{"Devices","Record","DownloadSpeech","Wave","Run","Fold","Settings","ModelLink"})
            Btn(name).IsEnabled=!busy;
        Get<ComboBox>("Device").IsEnabled=Get<ComboBox>("SpeechEngine").IsEnabled=Hands.IsEnabled=!busy;
        Get<StackPanel>("SpeechKey").IsEnabled=!busy;
        // Disabling the held button would release mouse capture before the first sample.
        Btn("Talk").IsEnabled=!busy || heldSpeech;
    }
    async void Dictate(string command,bool hold)
    {
        if(LiveBusy || recording!=null || active!=null || voice.Listening || voice.Transcribing || loadingReview || closing) return;
        if(command=="record") StopNarration();
        bool list=command=="devices", install=command=="install";
        var device=Get<ComboBox>("Device");
        var record=Btn("Record");
        if(list) {
            device.ItemsSource=null;
            Get<StackPanel>("Dictation").Visibility=Visibility.Collapsed;
        }
        string spec=SpeechSpec, vendor=SpeechVendor;
        var json=new JavaScriptSerializer();
        using(var proc=new Process()) {
            try {
                var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"runtime\python.exe");
                proc.StartInfo=new ProcessStartInfo(path,"-I -B -X utf8 -m freefall.windows_audio "+(install?"install-ui":command)+(list?"":" "+spec)) {
                    CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,
                    RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8
                };
                string env=Credentials.EnvName(vendor);
                if(!list && !install && env!=null) {
                    string saved=Credentials.Read(env);
                    if(!String.IsNullOrEmpty(saved)) proc.StartInfo.EnvironmentVariables[env]=saved;
                }
                proc.Start();
                recording=proc;
                downloadingSpeech=install;
                finishingSpeech=false;
                heldSpeech=hold;
                proc.BeginErrorReadLine();
                SpeechBusy(true);
                Status(list?"Looking for microphones…":install?"Checking speech files…":"Opening the microphone…");
                if(!list && !install) {
                    var selected=device.SelectedItem as Microphone;
                    byte[] data=Encoding.UTF8.GetBytes(json.Serialize(selected!=null && !selected.isDefault?selected:null)+"\n");
                    proc.StandardInput.BaseStream.Write(data,0,data.Length);
                    proc.StandardInput.BaseStream.Flush();
                }
                bool quiet=false;
                while(true) {
                    var read=proc.StandardOutput.ReadLineAsync();
                    if(await Task.WhenAny(read,Task.Delay(180000))!=read) {
                        if(recording==proc) {StopRecording();Status("Speech session timed out.");}
                        break;
                    }
                    if(recording!=proc || closing) break;
                    string line=await read;
                    if(line==null) {Status("Speech helper exited unexpectedly. Try again.");break;}
                    var reply=json.Deserialize<AudioReply>(line);
                    if(reply==null) {Status("Speech helper returned an empty response.");break;}
                    if(reply.error!=null) {Status(reply.error);break;}
                    if(reply.level.HasValue) {
                        if(!finishingSpeech) ShowInputLevel(reply.level.Value);
                        continue;
                    }
                    if(reply.partial!=null) {
                        if(!finishingSpeech && !String.IsNullOrWhiteSpace(reply.partial)) PrepareButton(reply.partial);
                        continue;
                    }
                    if(reply.quiet) {quiet=true;continue;}
                    if(reply.progress.HasValue) {
                        Status("Downloading and checking "+spec+" · "+reply.progress+"%");
                        continue;
                    }
                    if(reply.installed) Status("Verified. Hold the microphone to speak offline.");
                    else if(list) {
                        device.ItemsSource=reply.devices;
                        device.SelectedItem=Array.Find(reply.devices,m=>m.isDefault);
                        bool found=reply.devices.Length>0;
                        Get<StackPanel>("Dictation").Visibility=found?Visibility.Visible:Visibility.Collapsed;
                        if(!found) Status("No microphone found. Check Input in Windows Sound settings.");
                        else if(device.SelectedItem==null) Status("Choose a microphone, then press Start recording.");
                        else Status("Using your Windows default. Choose another microphone only if needed.");
                    } else if(reply.ready) {
                        if(!finishingSpeech) {
                            DiscardDraft();
                            PrepareButton(null);
                            record.Content="Finish recording";
                            record.IsEnabled=!hold;
                            Label("Recording","#F85A2A");
                            Status(hold?"Listening. Release to finish.":"Recording for up to 60 seconds. Stop discards audio.");
                        }
                        continue;
                    } else if(reply.full) {
                        Status("60-second limit reached. Finishing recording…");
                        FinishSpeech();
                        continue;
                    } else if(reply.confirm) {
                        var warning=quiet?"Very quiet recording. Choose No to retry or change the microphone in Settings.\n\n":"";
                        var choice=MessageBox.Show(win,warning+"Send this recording to "+spec+" for transcription? Charges may apply.",
                            "Share audio",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No);
                        if(recording!=proc || closing) break;
                        if(choice!=MessageBoxResult.Yes) {Status("Recording discarded. No audio sent.");break;}
                        proc.StandardInput.WriteLine("transcribe");
                        Status("Transcribing with "+vendor+"…");
                        continue;
                    } else if(!String.IsNullOrWhiteSpace(reply.text)) {
                        Request.Text=reply.text;
                        Status("Review the transcript before pressing Run.");
                    } else Status("No speech recognized.");
                    break;
                }
            } catch(Exception e) {
                if(recording==proc || recording==null) {
                    Diagnostic("dictation",e.GetType().Name);
                    if(!closing) Status("Speech interrupted. Check the device and runtime.");
                }
            } finally {
                if(recording==proc) StopRecording();
                if(!closing && recording==null) {
                    SpeechBusy(false);
                    record.Content="Start recording";
                    Label("Ready","#28A578");
                }
            }
        }
    }
}
