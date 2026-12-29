using System;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

internal class Preferences {
    public bool tray=true,auto=false,tight=false,count=false;
}
internal sealed class MainForm : Form {
    const string Address="https://codex-switcher.invalid/index.html";
    readonly bool demo,test,fromStartup;
    bool firstTrayLaunch,demoStartup;
    readonly WebView2 web=new WebView2();
    readonly JavaScriptSerializer json=new JavaScriptSerializer();
    readonly NotifyIcon tray=new NotifyIcon();
    readonly System.Windows.Forms.Timer pulse=new System.Windows.Forms.Timer{Interval=350};
    readonly System.Threading.EventWaitHandle wake;
    readonly ToolStripMenuItem info=new ToolStripMenuItem("等待刷新"){Enabled=false};
    readonly ToolStripMenuItem cancelLogin=new ToolStripMenuItem("取消登录"){Visible=false};
    readonly string prefsFile;
    readonly DemoEngine samples;
    readonly ContextMenuStrip menu=new ContextMenuStrip();
    Preferences prefs=new Preferences();
    Engine engine;
    Report last;
    LoginAttempt login;
    string lastPhase,completedTicket,completedLoginError;
    bool exitAfterLogin;
    bool busy,ready,quit,testing,notified,settingsPending;
    DateTime due=DateTime.UtcNow.AddMinutes(5);
    long scheduled;
    internal int ExitCode;
    internal MainForm(bool demo,bool test,System.Threading.EventWaitHandle wake,bool inTray){
        this.demo=demo;this.test=test;this.wake=wake;
        fromStartup=firstTrayLaunch=inTray;
        prefsFile=Path.Combine(Program.BaseDir,demo?"demo-settings.json":"settings.json");
        if(!test){try{if(File.Exists(Vault.Check(prefsFile)))prefs=json.Deserialize<Preferences>(File.ReadAllText(prefsFile))??new Preferences();}catch{}}
        if(demo)samples=new DemoEngine();
        Text=Program.Title+(demo?" · 演示":"");
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        BackColor=Color.FromArgb(244,247,248);
        AutoScaleMode=AutoScaleMode.None;

        StartPosition=FormStartPosition.CenterScreen;
        float scale;using(var graphics=CreateGraphics())scale=graphics.DpiX/96f;
        MinimumSize=new Size((int)(436*scale),(int)(445*scale));
        ClientSize=new Size((int)(824*scale),(int)(705*scale));
        web.Dock=DockStyle.Fill;web.DefaultBackgroundColor=BackColor;
        Controls.Add(web);
        tray.Text=Text;tray.Icon=Icon;tray.ContextMenuStrip=menu;
        menu.Items.Add(info);menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("打开"+Program.Title,null,(s,e)=>BringBack());
        cancelLogin.Click+=delegate{CancelLogin();};
        menu.Items.Add(cancelLogin);
        menu.Items.Add("刷新额度",null,async (s,e)=>await RefreshReport());
        menu.Items.Add("设置",null,delegate{
            BringBack();
            if(ready)Post("settings",null,null);
            else settingsPending=true;
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出",null,delegate{ExitApp();});
        tray.MouseClick+=(s,e)=>{if(e.Button==MouseButtons.Left)BringBack();};
        if(!fromStartup)Shown+=Start;
        Resize+=(s,e)=>{if(WindowState==FormWindowState.Minimized&&prefs.tray&&ready)Hide();};
        pulse.Tick+=Tick;
    }
    // Application.Run normally shows the form straight away. At sign-in,
    // create only its handle so the existing tray and message loop work
    // without flashing a window or stealing focus.
    protected override void SetVisibleCore(bool value){
        if(firstTrayLaunch && value){
            firstTrayLaunch=false;
            if(!IsHandleCreated)CreateHandle();
            BeginInvoke(new Action(()=>Start(this,EventArgs.Empty)));
            return;
        }
        base.SetVisibleCore(value);
    }
    void BringBack(){
        if(!Visible)Show();
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        Activate();BringToFront();
    }
    void ExitApp(){
        if(login!=null){
            exitAfterLogin=true;
            CancelLogin();
            return;
        }
        if(busy){BringBack();Post("tip",null,"请等待当前操作结束后再退出。");return;}
        quit=true;Close();
    }
    async void Tick(object sender,EventArgs e){
        if(wake.WaitOne(0))BringBack();
        if(login!=null)ReportLogin(false);
        if(busy||!ready||test)return;
        if(scheduled>0&&DateTimeOffset.UtcNow.ToUnixTimeSeconds()>=scheduled){
            scheduled=0;BringBack();
            await RefreshReport(true);
        }else if(prefs.auto&&DateTime.UtcNow>=due)await RefreshReport();
    }
    async Task RefreshReport(bool waiting=false){
        if(!ready||busy)return;
        await Dispatch(new Input{op="refresh"},waiting?"checked":"background");
    }
    async void Start(object sender,EventArgs e){
        try{
            tray.Visible=true;pulse.Start();
            var area=Screen.FromControl(this).WorkingArea;
            if(Height>area.Height||Width>area.Width){
                Width=Math.Min(area.Width,Width);Height=Math.Min(area.Height,Height);
                CenterToScreen();
            }
            var env=await CoreWebView2Environment.CreateAsync(null,Vault.Check(Program.Profile));
            await web.EnsureCoreWebView2Async(env);
            if(IsDisposed)return;
            var core=web.CoreWebView2;
            core.Settings.AreDevToolsEnabled=false;
            core.Settings.AreDefaultContextMenusEnabled=false;
            core.Settings.AreBrowserAcceleratorKeysEnabled=false;
            core.Settings.IsStatusBarEnabled=false;
            core.Settings.IsZoomControlEnabled=false;
            core.Settings.IsPasswordAutosaveEnabled=false;
            core.Settings.IsGeneralAutofillEnabled=false;
            core.Settings.AreHostObjectsAllowed=false;
            core.NavigationStarting+=(s,a)=>{a.Cancel=a.Uri!=Address;};
            core.NewWindowRequested+=(s,a)=>{a.Handled=true;};
            core.PermissionRequested+=(s,a)=>{a.State=CoreWebView2PermissionState.Deny;};
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            core.WebResourceRequested+=(s,a)=>{
                bool main=a.Request.Uri==Address&&a.ResourceContext==CoreWebView2WebResourceContext.Document;
                a.Response=env.CreateWebResourceResponse(main?new MemoryStream(Program.Resource("App.Ui")):null,
                    main?200:404,main?"OK":"Not Found","Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
            };
            core.NavigationCompleted+=(s,a)=>{if(!a.IsSuccess)Failed("面板加载失败。");};
            core.WebMessageReceived+=Receive;
            core.Navigate(Address);
            if(test){await Task.Delay(32000);if(!IsDisposed&&!testing)Failed("演示面板启动超时。");}
        }catch(Exception ex){Failed("无法载入界面。请检查 WebView2 运行时。\n"+ex.GetType().Name);}
    }
    void Failed(string reason){
        if(IsDisposed)return;
        ExitCode=1;quit=true;
        if(!test&&(!fromStartup||Visible))MessageBox.Show(this,reason,Program.Title);
        Close();
    }
    void Post(string kind,Report report,string error,object startup=null,LoginProgress progress=null,string ticket=null){
        if(IsDisposed||web.CoreWebView2==null)return;
        try{web.CoreWebView2.PostWebMessageAsJson(json.Serialize(new{kind=kind,report=report,error=error,demo=demo,prefs=prefs,scheduled=scheduled,startup=startup,progress=progress,ticket=ticket}));}
        catch(InvalidOperationException){}
    }
    void ReportLogin(bool force){
        if(login==null)return;
        var state=login.Read();
        if(!force&&state.phase==lastPhase)return;
        lastPhase=state.phase;
        cancelLogin.Visible=state.canCancel;
        Post("loginProgress",null,null,progress:state,ticket:state.ticket);
    }
    void CancelLogin(){
        if(login==null)return;
        login.Cancel();
        ReportLogin(true);
    }
    void LoginAction(Input req){
        if(String.IsNullOrEmpty(req.ticket))return;
        if(login==null||req.ticket!=login.Ticket){
            // If a window was hidden or suspended when the result arrived,
            // replay the final status only. Never replay a retired URL.
            if(req.ticket==completedTicket && req.op!="copyLogin")
                Post(completedLoginError==null?"report":"error",completedLoginError==null?last:null,
                    completedLoginError,ticket:req.ticket);
            return;
        }
        if(req.op=="cancelLogin"){CancelLogin();return;}
        if(req.op=="loginStatus"){ReportLogin(true);return;}
        if(req.op=="demoLoginResult"){
            if(demo&&login.Read().phase=="waiting")samples.FinishLogin(req.confirmed);
            return;
        }
        var state=login.Read();
        if(state.url==null||state.phase!="waiting"){ReportLogin(true);return;}
        string failure=null;
        if(!demo){
            try{
                var data=new DataObject();
                data.SetText(state.url,TextDataFormat.UnicodeText);
                data.SetData("ExcludeClipboardContentFromMonitorProcessing",false,new MemoryStream(new byte[4]));
                Clipboard.SetDataObject(data,true,3,40);
            }catch{failure="复制失败，请选中链接后按 Ctrl+C。";}
        }
        Post("loginCopied",null,failure,ticket:state.ticket);
    }
    void StartupSetting(bool? wanted){
        // The demo and self-test never touch Windows startup settings.
        if(demo){
            if(wanted.HasValue)demoStartup=wanted.Value;
            Post("startup",null,null,new{enabled=demoStartup,locked=false,other=false});
            return;
        }
        try{
            var item=LoginStartup.ForUser(Application.ExecutablePath);
            string error=null;
            if(wanted.HasValue){
                try{item.SetEnabled(wanted.Value);}
                catch{error="未能更改开机自启，请检查 Windows 启动文件夹的权限。";}
            }
            var state=item.Read();
            bool enabled=state==LoginStartup.State.On,locked=state==LoginStartup.State.Conflict;
            if(locked)error="启动文件夹中有同名快捷方式，已保留原文件。";
            else if(wanted.HasValue&&enabled!=wanted.Value&&error==null)
                error="启动项已变化，请重新打开设置核对。";
            Post("startup",null,error,new{enabled=enabled,locked=locked,other=state==LoginStartup.State.OtherCopy});
        }catch{
            Post("startup",null,"无法读取启动项，请检查 Windows 启动文件夹后重新打开设置。",
                new{enabled=false,locked=true,other=false});
        }
    }
    async void Receive(object sender,CoreWebView2WebMessageReceivedEventArgs a){
        if(a.Source!=Address || web.Source.AbsoluteUri!=Address)return;
        Input req;
        try{if(a.WebMessageAsJson.Length>4096)return;req=json.Deserialize<Input>(a.WebMessageAsJson);}catch{return;}
        if(req==null)return;
        if(req.op=="loginStatus"||req.op=="cancelLogin"||req.op=="copyLogin"||req.op=="demoLoginResult"){
            LoginAction(req);return;
        }
        if(req.op=="startupStatus" || req.op=="startup"){
            StartupSetting(req.op=="startup"&&ready?req.enabled:null);
            return;
        }
        if(req.op=="prefs"){
            var newPrefs=new Preferences{tray=req.tray,tight=req.tight,auto=req.auto,count=req.count};
            try{
                if(!test)Vault.Atomic(prefsFile,Vault.Utf.GetBytes(json.Serialize(newPrefs)));
                prefs=newPrefs;due=DateTime.UtcNow.AddMinutes(5);Post("preferences",null,null);
            }catch{Post("tip",null,"保存设置失败。");}
            return;
        }
        if(req.op=="quit"){ExitApp();return;}
        if(req.op=="cancel"){scheduled=0;Post("timer",null,null);return;}
        if(req.op=="wait"){
            if(last==null||req.ids==null)return;
            var selected=last.rows.Where(x=>req.ids.Contains(x.id)&&x.h!=null&&x.h.t.HasValue).ToArray();
            if(selected.Length==0){Post("tip",null,"请刷新后再设定提醒。");return;}
            scheduled=selected.Max(x=>x.h.t.Value)+30;Post("timer",null,null);return;
        }
        if(req.op=="licenses"){
            string terms=Program.TextOf("App.License")+Environment.NewLine+Program.TextOf("App.Notice");
            using(var f=new Form{Text="WebView2 许可与声明",StartPosition=FormStartPosition.CenterParent,Size=new Size(610,480)}){
                f.Controls.Add(new TextBox{Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,Text=terms});
                f.ShowDialog(this);
            }
            return;
        }
        if(req.op=="list"){
            ready=true;
            Post("preferences",null,null);
            if(settingsPending){settingsPending=false;Post("settings",null,null);}
        }
        if(!ready||busy){Post("error",null,"已有操作正在进行，完成后请重试。");return;}
        if(!new[]{"list","refresh","add","register","rename","switch","sync","remove","renew","reset","fast"}.Contains(req.op))return;
        if(!demo&&(req.op=="fast"||req.op=="reset"))return;
        if(req.op=="add"||req.op=="renew"){
            if(!req.confirmed||String.IsNullOrEmpty(req.ticket)||req.ticket.Length>64||req.ticket==completedTicket){
                Post("error",null,"登录请求无效，请重新获取链接。");return;
            }
        }
        if(req.op=="sync"||req.op=="switch")scheduled=0;
        await Dispatch(req,"report");
    }
    async Task Dispatch(Input req,string kind){
        if(busy||IsDisposed)return;
        busy=true;
        LoginAttempt attempt=null;
        if(req.op=="add"||req.op=="renew"){
            login=attempt=new LoginAttempt(req.ticket,Bridge.LoginMs);
            lastPhase=null;
            ReportLogin(true);
        }
        string error=null;
        Report rep=null;
        try{
            rep=await Task.Run(delegate{
                if(demo)return samples.Run(req,attempt);
                if(engine==null)engine=new Engine(Program.BaseDir);
                return engine.Run(req,attempt);
            });
            if(IsDisposed)return;
            last=rep;
            var current=rep.rows.FirstOrDefault(x=>x.active);
            string tip=current==null?(rep.rows.Length==0?"尚未登记账号":"请检查登录"):
                current.name+"  ·  5h "+Percent(current.h)+"  ·  每周 "+Percent(current.w);
            info.Text=tip.Replace("&","&&");
            tray.Text=Text+"\n"+(tip.Length>44?tip.Substring(0,43)+"…":tip);
        }catch(OperationCanceledException){
            error="已取消登录。原有账号和当前登录均未更改。";
        }catch(Exception ex){
            error=ex is InvalidOperationException?ex.Message:"操作未完成。请检查 Codex 登录、账号目录或网络，然后刷新核对。";
        }finally{
            if(attempt!=null){
                completedTicket=req.ticket;completedLoginError=error;
                login=null;attempt.Dispose();
                if(!IsDisposed)cancelLogin.Visible=false;
            }
            busy=false;due=DateTime.UtcNow.AddMinutes(5);
        }
        if(IsDisposed)return;
        if(exitAfterLogin){quit=true;Close();return;}
        Post(error==null?kind:"error",error==null?rep:null,error,ticket:attempt==null?null:req.ticket);
        if(test&&!testing&&!IsDisposed){testing=true;await CheckDemo();}
    }
    static string Percent(Period a){return a==null?"—":a.p+"%";}
    protected override void OnFormClosing(FormClosingEventArgs e){
        if(e.CloseReason==CloseReason.UserClosing&&!quit&&ready&&(prefs.tray||busy||scheduled>0)){
            e.Cancel=true;Hide();
            if(!notified&&!test){tray.ShowBalloonTip(1500,Program.Title,"仍在系统托盘运行。右键图标可完全退出。",ToolTipIcon.Info);notified=true;}
            return;
        }
        base.OnFormClosing(e);
    }
    protected override void OnFormClosed(FormClosedEventArgs e){
        pulse.Stop();pulse.Dispose();tray.Visible=false;tray.Dispose();menu.Dispose();base.OnFormClosed(e);
    }
    async Task VerifyUi(string command,string predicate){
        if(!test||!demo)throw new InvalidOperationException();
        await web.CoreWebView2.ExecuteScriptAsync(command);
        for(int step=0;step<75;step++){
            await Task.Delay(60);
            if((await web.CoreWebView2.ExecuteScriptAsync("!!("+predicate+")"))=="true")return;
        }
        throw new TimeoutException();
    }
    async Task CheckDemo(){
        // This branch is available only with --self-test, which always uses the demo backend.
        try{
            await Task.Delay(650);
            string dom=await web.CoreWebView2.ExecuteScriptAsync("document.title+'|'+document.querySelectorAll('article.account').length+'|'+document.querySelectorAll('.meter').length");
            if(dom!="\"Codex切换器|3|6\""||!tray.Visible)throw new Exception();
            if(fromStartup){
                if(Visible)throw new Exception();
                // A second sign-in launch must stay quiet. A manual launch
                // should open this existing tray instance instead.
                foreach(bool quiet in new[]{true,false}){
                    var launch=new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath,
                        quiet?"--self-test --startup":"--self-test"){UseShellExecute=false,WindowStyle=System.Diagnostics.ProcessWindowStyle.Hidden};
                    using(var second=System.Diagnostics.Process.Start(launch)){
                        if(!second.WaitForExit(5000)||second.ExitCode!=0)throw new Exception();
                    }
                    await Task.Delay(850);
                    if(Visible==quiet)throw new Exception();
                }
                quit=true;Close();return;
            }
            Close();if(Visible||IsDisposed)throw new Exception();
            BringBack();if(!Visible)throw new Exception();
            await Task.Delay(450);
            string f=Path.Combine(Environment.CurrentDirectory,"ui-selftest.png");
            using(var output=new FileStream(f,FileMode.CreateNew,FileAccess.Write))await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,output);
            await VerifyUi("el('sync').click()","dlg.open && !!document.querySelector('[data-choice]')");
            await VerifyUi("all('[data-choice]')[1].click();all('[data-choice]')[2].click()","el('commit').disabled");
            await VerifyUi("el('agree').click()","!el('commit').disabled");
            using(var output=new FileStream(Path.Combine(Environment.CurrentDirectory,"sync-selftest.png"),FileMode.CreateNew,FileAccess.Write))
                await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,output);
            await VerifyUi("el('commit').click()","!busy && el('notice').textContent.includes('相差 1 秒')");
            await VerifyUi("document.querySelector('button.switch').click(); el('ok').click()","!busy && rows[0].name==='开发账号'");
            await VerifyUi("el('settings').click()","!el('startup').disabled && !el('startup').checked");
            await VerifyUi("el('startup').click()","!el('startup').disabled && el('startup').checked");
            await VerifyUi("el('close').click();el('settings').click()","!el('startup').disabled && el('startup').checked");
            await Task.Delay(240);
            using(var output=new FileStream(Path.Combine(Environment.CurrentDirectory,"settings-selftest.png"),FileMode.CreateNew,FileAccess.Write))
                await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,output);
            await VerifyUi("el('startup').click()","!el('startup').disabled && !el('startup').checked");
            await VerifyUi("document.querySelector('[data-pref=tight]').click();el('close').click()","document.body.classList.contains('compact')");
            await VerifyUi("el('add').click(); el('alias').value='试用'; el('ok').click()",
                "busy && login.phase==='waiting' && !el('loginLinkRow').hidden && !el('settings').disabled");
            await Task.Delay(250);
            using(var output=new FileStream(Path.Combine(Environment.CurrentDirectory,"login-selftest.png"),FileMode.CreateNew,FileAccess.Write))
                await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,output);
            await VerifyUi("el('copyLogin').click()","el('loginCopyHint').textContent.includes('演示模式')");
            await VerifyUi("el('demoFailure').click()","!busy && rows.length===3 && !!el('retryLogin') && !el('refresh').disabled && !el('loginLink').value");
            await VerifyUi("el('retryLogin').click()","el('alias').value==='试用'");
            await VerifyUi("el('ok').click()","busy && login.phase==='waiting'");
            await VerifyUi("el('cancelLogin').click()","!busy && !el('add').disabled && !el('loginLink').value && el('notice').textContent.includes('已取消')");
            await VerifyUi("el('retryLogin').click();el('ok').click()","busy && login.phase==='waiting'");
            if(!cancelLogin.Available)throw new Exception();
            cancelLogin.PerformClick();
            await VerifyUi("void 0","!busy && !el('settings').disabled && el('loginFlow').hidden");
            await VerifyUi("el('retryLogin').click();el('ok').click()","busy && login.phase==='waiting'");
            await VerifyUi("el('demoSuccess').click()","!busy && rows.length===4 && !el('loginLink').value");
            await VerifyUi("el('add').click(); el('alias').value='退出测试'; el('ok').click()","busy && login.phase==='waiting'");
            ExitCode=0;
            ExitApp();
            return;
        }catch{ExitCode=2;}
        quit=true;Close();
    }
}
