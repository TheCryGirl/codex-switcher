// Explicit opt-in integration check. Calls only the app's usual quota refresh.
// No email, account IDs, tokens or percentages in output. Never changes the selected account.
using System;
using System.IO;
using System.Linq;
using System.Threading;
internal static class UsageCheck {
    static int Main(string[] args) {
        if(args.Length!=1||args[0]!="--refresh-only")return 8;
        bool owned;
        using(var gate=new Mutex(true,@"Local\CodexSwitcher.Local",out owned)){
            if(!owned)return 10;
            try {
                var report=new Engine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Tongke")).Run(new Input{op="list"});
                Console.WriteLine("profiles={0}, active={1}, ready={2}, five-hour={3}, weekly={4}",report.rows.Length,
                   report.rows.Count(x=>x.active),report.rows.Count(x=>x.err==null),
                   report.rows.Count(x=>x.h!=null),report.rows.Count(x=>x.w!=null));
                foreach(var row in report.rows)
                    Console.WriteLine("active={0} temporary={1} ok={2} h={3} w={4}",row.active,row.temporary,row.err==null,row.h!=null,row.w!=null);
                foreach(var issue in report.rows.Where(x=>x.err!=null).Select(x=>x.err).Distinct()){
                    if(issue.Length<110&&issue.IndexOf('@')<0)Console.WriteLine(issue);
                }
                return report.rows.All(x=>x.err==null)&&report.rows.Count(x=>x.active)==1?0:3;
            } catch(Exception ex){Console.WriteLine(ex.GetType().Name);return 4;}
            finally{gate.ReleaseMutex();}
        }
    }
}
