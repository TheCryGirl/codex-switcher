using System;
using System.Linq;
using System.Threading;
using System.Collections.Generic;

internal sealed class DemoEngine {
    readonly List<Card> list=new List<Card>();
    int serial;
    public DemoEngine(){Reset();}
    static long Now(){return DateTimeOffset.UtcNow.ToUnixTimeSeconds();}
    void Add(string name,string email,int hp,int wp,long after,long weekly){
        var n=Now();
        list.Add(new Card{id="example"+(++serial),name=name,mail=email,plan="Plus",
            h=new Period{p=hp,t=after==0?(long?)null:n+after},
            w=new Period{p=wp,t=n+weekly}, active=list.Count==0});
    }
    void Reset(){
        list.Clear();serial=0;
        Add("主账号","m•••@example.com",74,86,6450,184220);
        Add("开发账号","d•••@example.com",100,62,0,356890);
        Add("学习账号","s•••@example.com",100,38,0,425220);
    }
    int outcome;
    public void FinishLogin(bool success){Interlocked.Exchange(ref outcome,success?1:-1);}
    public Report Run(Input req,LoginAttempt login=null){
        if(login!=null){
            Interlocked.Exchange(ref outcome,0);
            login.ShowLink("https://example.invalid/demo-login?preview=only");
            var clock=System.Diagnostics.Stopwatch.StartNew();
            while(Volatile.Read(ref outcome)==0){
                if(login.Token.WaitHandle.WaitOne(40))login.Token.ThrowIfCancellationRequested();
                if(clock.ElapsedMilliseconds>=Bridge.LoginMs)throw new InvalidOperationException("登录等待超时，请重新获取链接。");
            }
            if(Volatile.Read(ref outcome)<0)throw new InvalidOperationException("模拟登录失败，原有账号未更改。");
            login.Verify();login.BeginSave();
        }
        var r=list.Find(a=>a.id==req.id);
        string msg="";
        switch(req.op){
            case "switch":if(req.confirmed&&r!=null){
                foreach(var v in list)v.active=r==v;msg="已模拟切换到 "+r.name;
            }break;
            case "remove":if(req.confirmed&&r!=null&&!r.active)list.Remove(r);break;
            case "rename":if(r!=null)r.name=req.name;break;
            case "register":list.First(a=>a.active).name=req.name;break;
            case "add":Add(req.name,"n•••@example.com",100,100,0,605000);break;
            case "renew":msg="已模拟重新登录。";break;
            case "reset":Reset();break;
            case "fast":
                foreach(var item in list.Where(x=>req.ids.Contains(x.id))){
                    item.h=new Period{p=100};item.until=0;item.result=null;
                }
                msg="已模拟等待到期。";break;
            case "sync":
                var chosen=list.Where(x=>req.ids.Contains(x.id)).ToArray();long start=Now();
                if(!req.confirmed||!Guard.Group(chosen,start))throw new InvalidOperationException("模拟账号尚未就绪。");
                int i=0;
                foreach(var item in chosen){
                    item.until=start+18000+i++;
                    item.h=new Period{p=99,t=item.until};
                    item.result="模拟重置 · "+DateTimeOffset.FromUnixTimeSeconds(item.until).LocalDateTime.ToString("HH:mm:ss");
                }
                msg="演示完成，未发送请求。"+(i>1?"模拟重置时间相差 "+(i-1)+" 秒。":"");break;
            case "refresh":msg="演示用量已更新。";break;
        }
        return new Report{rows=list.OrderByDescending(a=>a.active).ToArray(),stamp=Now(),msg=msg};
    }
}
