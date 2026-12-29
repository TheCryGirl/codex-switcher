using System;
using System.Diagnostics;
using System.Threading;

// One private app-server per attempt. The public ticket belongs to this UI
// operation, never to the underlying OAuth protocol. It cannot authorize login.
internal sealed class LoginProgress {
    public string ticket, phase, url;
    public int seconds;
    public bool canCancel;
}
internal sealed class LoginAttempt : IDisposable {
    readonly object gate=new object();
    readonly CancellationTokenSource source=new CancellationTokenSource();
    readonly Stopwatch clock=new Stopwatch();
    readonly int lifetime;
    internal readonly string Ticket;
    string phase="prepare", link;
    bool saving;
    internal LoginAttempt(string ticket,int milliseconds){
        Ticket=ticket; lifetime=milliseconds;
    }
    internal CancellationToken Token { get { return source.Token; } }
    internal void ShowLink(string url){
        lock(gate){
            Token.ThrowIfCancellationRequested();
            phase="waiting";link=url;clock.Restart();
        }
    }
    internal void Verify(){
        lock(gate){
            link=null;
            Token.ThrowIfCancellationRequested();
            phase="verify";
        }
    }
    internal void BeginSave(){
        // Cancellation and the decision to persist a verified result must
        // never succeed together. Once saving starts we let it finish.
        lock(gate){
            Token.ThrowIfCancellationRequested();
            saving=true;link=null;phase="save";
        }
    }
    internal void Refresh(){
        lock(gate){phase="refresh";}
    }
    internal bool Cancel(){
        lock(gate){
            if(saving)return false;
            link=null;phase="cancel";
            if(!source.IsCancellationRequested)source.Cancel();
            return true;
        }
    }
    internal LoginProgress Read(){
        lock(gate){
            int seconds=phase=="waiting"?(int)Math.Max(0,(lifetime-clock.ElapsedMilliseconds+999)/1000):0;
            return new LoginProgress{ticket=Ticket,phase=phase,seconds=seconds,
                canCancel=!saving&&!source.IsCancellationRequested,url=seconds>0?link:null};
        }
    }
    public void Dispose(){
        lock(gate){link=null;source.Dispose();}
    }
}
