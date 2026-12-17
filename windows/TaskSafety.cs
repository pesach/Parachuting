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
            if(point!=null) return point;
            if(clock.ElapsedMilliseconds>=4000) break;
            await Task.Delay(180,token);
        }
        return null;
    }

    // A changed frame is a cue to replan, never proof that the action succeeded.
    static async Task<bool> WaitForChange(long hwnd,object owner,string before,Plan action,string taskMode,CancellationToken token)
    {
        var clock=Stopwatch.StartNew();
        do {
            await Task.Delay(140,token);
            if(Desktop.DriveInterrupted) return false;
            if(await Task.Run(()=>{
                CheckOwner(hwnd,owner);
                return !Desktop.VisiblySame(before,Desktop.Capture(hwnd),action.x,action.y,action.Point(taskMode));
            },token)) return true;
        } while(clock.ElapsedMilliseconds<1400);
        return false;
    }

    // Approval can occur on key-down. Keep focus here until release so the
    // target cannot receive a trailing Enter or trigger a false takeover.
    async Task WaitForApprovalRelease(CancellationToken token)
    {
        var clock=Stopwatch.StartNew();
        while(GetAsyncKeyState(13)<0 || GetAsyncKeyState(0x59)<0 ||
              GetAsyncKeyState(32)<0 || GetAsyncKeyState(1)<0) {
            if(clock.ElapsedMilliseconds>=1500 || !win.IsActive)
                throw new InvalidOperationException("Release the approval key or button and review the action again.");
            await Task.Delay(20,token);
        }
        token.ThrowIfCancellationRequested();
        if(!win.IsActive) throw new InvalidOperationException("Parachuting lost focus. Review the action again.");
    }

    bool pausedForUser;

    async Task<bool> ResumeDrive(CancellationToken token,TaskReceipt receipt,System.Collections.Generic.List<string> history,int limit)
    {
        token.ThrowIfCancellationRequested();
        // A discarded proposal still spent a turn. Do not offer Resume if it would
        // skip the next capture and immediately run a queued request.
        if(receipt.Turns>=limit) {
            Cancel();
            receipt.Outcome="Drive stopped at the turn limit";
            Status(receipt.Outcome+". Review the window and run again when ready. The queue was cleared.");
            return false;
        }
        pausedForUser=true;
        try {
            var prompt=new Plan {op="ask",text="You took over. Resume from a fresh view? Every action still needs approval.",
                choices=new[]{"Resume","Stop"}};
            string answer=await AskChoice(null,prompt,"Drive paused",token);
            if(answer=="Resume" && !token.IsCancellationRequested) {
                const string intervention="User intervened. Check the fresh view before continuing. Do not repeat prior actions.";
                if(history.Count==0 || history[history.Count-1]!=intervention) history.Add(intervention);
                return true;
            }
            receipt.Outcome="Stopped during takeover";
            Cancel();
            Status(receipt.Summary());
            return false;
        } finally {pausedForUser=false;}
    }
}