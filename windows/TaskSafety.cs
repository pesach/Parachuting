using System;
using System.Diagnostics;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

partial class Program
{
    // Existence is the lease. A thread-owned Mutex is reentrant on the shared UI thread.
    // The Windows CLI uses this panel. The optional server uses the same kernel name.
    static EventWaitHandle ClaimInput()
    {
        bool created;
        EventWaitHandle handle;
        using(var user=WindowsIdentity.GetCurrent())
            handle=new EventWaitHandle(false,EventResetMode.ManualReset,
                @"Local\Parachuting.Acting."+user.User.Value,out created);
        if(created) return handle;
        handle.Dispose();
        throw new InvalidOperationException("Another Parachuting task controls input. Stop it or use Preview.");
    }

    static void CheckOwner(long hwnd,object owner)
    {
        if(!ReferenceEquals(owner,Desktop.Identity(hwnd)))
            throw new InvalidOperationException("Window changed. Review a fresh request.");
    }

    async Task<int[]> WaitForButton(long hwnd,object owner,string name,CancellationToken token)
    {
        Status("Waiting for the button… Stop cancels the request.");
        var clock=Stopwatch.StartNew();
        while(clock.ElapsedMilliseconds<4000) {
            int[] point=await Task.Run(()=>{
                CheckOwner(hwnd,owner);
                return Desktop.NamedButton(hwnd,name,token);
            },token);
            token.ThrowIfCancellationRequested();
            if(clock.ElapsedMilliseconds>=4000) break;
            if(point!=null) return point;
            await Task.Delay(180,token);
        }
        return null;
    }

    // A changed frame is a cue to replan, never proof that the action succeeded.
    static async Task<bool> WaitForChange(long hwnd,object owner,string before,CancellationToken token)
    {
        var clock=Stopwatch.StartNew();
        do {
            await Task.Delay(140,token);
            if(Desktop.DriveInterrupted) return false;
            if(await Task.Run(()=>{
                CheckOwner(hwnd,owner);
                return !Desktop.VisiblySame(before,Desktop.Capture(hwnd));
            },token)) return true;
        } while(clock.ElapsedMilliseconds<1400);
        return false;
    }

    bool pausedForUser;

    async Task<bool> ResumeDrive(CancellationToken token,TaskReceipt receipt,System.Collections.Generic.List<string> history)
    {
        pausedForUser=true;
        try {
            var prompt=new Plan {op="ask",text="You took over. Resume from a fresh view? Every action still needs approval.",
                choices=new[]{"Resume","Stop"}};
            string answer=await AskChoice(null,prompt,"Drive paused",token);
            if(answer=="Resume" && !token.IsCancellationRequested) {
                history.Add("User intervened. Check the fresh view before continuing. Do not repeat prior actions.");
                return true;
            }
            receipt.Outcome="Stopped during takeover";
            Cancel();
            return false;
        } finally {pausedForUser=false;}
    }
}