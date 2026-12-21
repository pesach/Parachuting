using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

partial class Program
{
    // One worker per request, never shared across targets or permission prompts.
    sealed class Planner : IDisposable
    {
        readonly JavaScriptSerializer json=new JavaScriptSerializer {MaxJsonLength=64000000};
        readonly Process proc=new Process();
        string folder;
        bool started;
        CancellationTokenRegistration registration;
        void Stop()
        {
            try { if(started && !proc.HasExited) proc.Kill(); }
            catch(InvalidOperationException) {}
            catch(System.ComponentModel.Win32Exception) {}
        }
        sealed class WorkerEvent {
            public string @event {get;set;}
            public string text {get;set;}
        }
        public async Task<Plan> Think(object data,CancellationToken token,bool codex,string provider=null,Action<string> onProgress=null)
        {
            token.ThrowIfCancellationRequested();
            if(!started) {
                var path=Path.Combine(Path.GetDirectoryName(typeof(Planner).Assembly.Location),@"runtime\python.exe");
                proc.StartInfo=new ProcessStartInfo(path,"-I -B -X utf8 -m freefall.windows worker") {
                    CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,
                    RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8
                };
                proc.StartInfo.EnvironmentVariables.Remove("PARACHUTING_TURN");
                string env=Credentials.EnvName(provider);
                if(env!=null) {
                    string saved=Credentials.Read(env);
                    if(!String.IsNullOrEmpty(saved)) proc.StartInfo.EnvironmentVariables[env]=saved;
                }
                if(codex) {
                    folder=Path.Combine(Path.GetTempPath(),"Parachuting-"+Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(folder);
                    proc.StartInfo.EnvironmentVariables["PARACHUTING_TURN"]=folder;
                }
                proc.Start();
                started=true;
                registration=token.Register(Stop);
                // Drain without retaining provider output, which may contain private material.
                proc.BeginErrorReadLine();
            }
            var bytes=Encoding.UTF8.GetBytes(json.Serialize(data)+"\n");
            var input=proc.StandardInput.BaseStream;
            await input.WriteAsync(bytes,0,bytes.Length,token);
            await input.FlushAsync(token);
            string result=null;
            while(true) {
                result=await proc.StandardOutput.ReadLineAsync();
                token.ThrowIfCancellationRequested();
                if(result==null) throw new InvalidOperationException("Planner exited early. Check the bundled runtime.");
                var ev=json.Deserialize<WorkerEvent>(result);
                if(ev!=null && ev.@event=="status" && !String.IsNullOrEmpty(ev.text)) {
                    if(onProgress!=null) onProgress(ev.text);
                    continue;
                }
                break;
            }
            var plan=json.Deserialize<Plan>(result);
            if(plan!=null && plan.error!=null) Diagnostic("planner",plan.error);
            return plan;
        }
        public void Dispose()
        {
            registration.Dispose();
            try {
                if(started && !proc.HasExited) {
                    proc.StandardInput.Close();
                    if(!proc.WaitForExit(1500)) Stop();
                }
            } catch(IOException) {Stop();}
            finally {
                proc.Dispose();
                if(folder!=null) {
                    try {
                        foreach(string file in new[]{"frame.jpg","schema.json","answer.json"})
                            File.Delete(Path.Combine(folder,file));
                        Directory.Delete(folder);
                    } catch(IOException) {Diagnostic("cleanup","Temporary file in use.");}
                    catch(UnauthorizedAccessException) {Diagnostic("cleanup","Temporary file access denied.");}
                }
            }
        }
    }

    static string DataPath {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Parachuting"); }
    }
    // Only fixed worker messages or exception class names. Never log requests or stderr.
    static void Diagnostic(string area,string category)
    {
        try {
            var dir=Directory.CreateDirectory(Path.Combine(DataPath,"logs"));
            var path=Path.Combine(dir.FullName,"desktop.log");
            if(File.Exists(path) && new FileInfo(path).Length>262144) {
                var rotated=path+".1";
                if(File.Exists(rotated)) File.Delete(rotated);
                File.Move(path,rotated);
            }
            File.AppendAllText(path,DateTime.UtcNow.ToString("o")+" "+area+" "+category+Environment.NewLine);
        } catch(IOException) {} catch(UnauthorizedAccessException) {}
    }

    static readonly System.Collections.Generic.HashSet<string> AllowedEventKinds = new System.Collections.Generic.HashSet<string> {
        "task_done","guard_trip","local_cmd","voice_fallback"
    };
    static readonly System.Collections.Generic.HashSet<string> AllowedEventOutcomes = new System.Collections.Generic.HashSet<string> {
        "done","no_progress","window_changed","cancelled","error","blocked","local_action","numbered_shown"
    };

    static readonly object DiagnosticLock = new object();

    // Allowlisted structured telemetry only: never accept prompts, titles, paths, keys or exception text.
    static void DiagnosticEvent(string kind,string outcome,int turns,int actions,long durationMs)
    {
        if(!AllowedEventKinds.Contains(kind) || !AllowedEventOutcomes.Contains(outcome)) return;
        int safeTurns=Math.Max(0,Math.Min(1000,turns));
        int safeActions=Math.Max(0,Math.Min(1000,actions));
        long safeMs=Math.Max(0,Math.Min(86400000,durationMs));
        try {
            string line=new JavaScriptSerializer().Serialize(new {
                ts=DateTime.UtcNow.ToString("o"),
                kind=kind,
                outcome=outcome,
                turns=safeTurns,
                actions=safeActions,
                ms=safeMs
            })+Environment.NewLine;
            lock(DiagnosticLock) {
                var dir=Directory.CreateDirectory(Path.Combine(DataPath,"logs"));
                var path=Path.Combine(dir.FullName,"events.jsonl");
                if(File.Exists(path) && new FileInfo(path).Length+line.Length>262144) {
                    var rotated=path+".1";
                    if(File.Exists(rotated)) File.Delete(rotated);
                    File.Move(path,rotated);
                }
                File.AppendAllText(path,line);
            }
        } catch(IOException) {} catch(UnauthorizedAccessException) {}
    }
}
