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
        public string text {get;set;}
        public string error {get;set;}
    }
    Process recording;
    void StopRecording()
    {
        var current=recording;
        recording=null;
        if(current==null) return;
        try {if(!current.HasExited) current.Kill();}
        catch(InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {}
    }
    async void Dictate(bool list)
    {
        var device=Get<ComboBox>("Device");
        var record=Btn("Record");
        if(recording!=null) {
            if(!list && record.IsEnabled) {
                record.IsEnabled=false;
                Status("Transcribing with OpenAI…");
                try {recording.StandardInput.WriteLine("transcribe");}
                catch(IOException) {StopRecording();Status("Recording ended. Try again.");}
            }
            return;
        }
        if(active!=null || voice.Listening || voice.Transcribing || loadingReview || closing) return;
        if(!list && device.SelectedItem==null) {Status("Choose a microphone first.");return;}
        if(list) {
            device.ItemsSource=null;
            Get<StackPanel>("Dictation").Visibility=Visibility.Collapsed;
        }
        var json=new JavaScriptSerializer();
        using(var proc=new Process()) {
            try {
                var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"runtime\python.exe");
                proc.StartInfo=new ProcessStartInfo(path,"-I -B -X utf8 -m freefall.windows_audio "+(list?"devices":"record")) {
                    CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,
                    RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8
                };
                if(!list) {
                    string saved=Credentials.Read("OPENAI_API_KEY");
                    if(!String.IsNullOrEmpty(saved)) proc.StartInfo.EnvironmentVariables["OPENAI_API_KEY"]=saved;
                }
                proc.Start();
                recording=proc;
                proc.BeginErrorReadLine();
                Btn("Devices").IsEnabled=device.IsEnabled=record.IsEnabled=false;
                Btn("Talk").IsEnabled=Hands.IsEnabled=Btn("Wave").IsEnabled=Btn("Run").IsEnabled=false;
                Btn("Fold").IsEnabled=Btn("Settings").IsEnabled=Btn("ModelLink").IsEnabled=false;
                Status(list?"Looking for microphones…":"Opening the microphone…");
                if(!list) {
                    byte[] data=Encoding.UTF8.GetBytes(json.Serialize(device.SelectedItem)+"\n");
                    proc.StandardInput.BaseStream.Write(data,0,data.Length);
                    proc.StandardInput.BaseStream.Flush();
                }
                while(true) {
                    var read=proc.StandardOutput.ReadLineAsync();
                    if(await Task.WhenAny(read,Task.Delay(100000))!=read) {
                        if(recording==proc) {StopRecording();Status("Audio session timed out.");}
                        break;
                    }
                    if(recording!=proc || closing) break;
                    string line=await read;
                    if(line==null) {Status("Audio helper exited unexpectedly. Try again.");break;}
                    var reply=json.Deserialize<AudioReply>(line);
                    if(reply==null) {Status("Audio helper returned an empty response.");break;}
                    if(reply.error!=null) {Status(reply.error);break;}
                    if(list) {
                        device.ItemsSource=reply.devices;
                        device.SelectedItem=Array.Find(reply.devices,m=>m.isDefault);
                        bool found=reply.devices.Length>0;
                        Get<StackPanel>("Dictation").Visibility=found?Visibility.Visible:Visibility.Collapsed;
                        if(!found) Status("No microphone found. Connect one and check Input in Windows Sound settings.");
                        else if(device.SelectedItem==null) Status("Choose a microphone, then press Start recording.");
                        else Status("Windows default selected. Press Start recording when ready.");
                    } else if(reply.ready) {
                        record.Content="Send audio to OpenAI";
                        record.IsEnabled=true;
                        Label("Recording","#F85A2A");
                        Status("Recording for up to 60 seconds. Stop discards unsent audio.");
                        continue;
                    } else if(reply.full) {
                        Label("Recorded","#E69C0A");
                        Status("60-second limit reached. Choose Send audio to OpenAI or Stop.");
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
                    if(!closing) Status("Audio session interrupted. Check the device and runtime.");
                }
            } finally {
                if(recording==proc) StopRecording();
                if(!closing && recording==null) {
                    Btn("Devices").IsEnabled=device.IsEnabled=record.IsEnabled=true;
                    Btn("Talk").IsEnabled=Hands.IsEnabled=Btn("Wave").IsEnabled=Btn("Run").IsEnabled=true;
                    Btn("Fold").IsEnabled=Btn("Settings").IsEnabled=Btn("ModelLink").IsEnabled=true;
                    record.Content="Start recording";
                    Label("Ready","#28A578");
                }
            }
        }
    }
}
