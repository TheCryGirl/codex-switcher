using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.IO;
// Only renders the setup form. Does not call installation or mutate the registry.
class Preview {
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [STAThread] static void Main(string[] args){
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        var asm=Assembly.LoadFile(Path.GetFullPath(args[0]));
        var setup=asm.GetType("Setup").GetMethod("Window",BindingFlags.Static|BindingFlags.NonPublic);
        using(Form f=(Form)setup.Invoke(null,new object[]{false,false})){
            f.ShowInTaskbar=false;
            f.Opacity=0;
            f.Show();
            Application.DoEvents();
            using(Bitmap b=new Bitmap(f.ClientSize.Width,f.ClientSize.Height)){
                using(var g=Graphics.FromImage(b)){
                    g.Clear(Color.White);
                    foreach(Control c in f.Controls){
                        if(!c.Visible)continue;
                        using(Bitmap control=new Bitmap(c.Width,c.Height)){
                            c.DrawToBitmap(control,new Rectangle(0,0,c.Width,c.Height));
                            g.DrawImageUnscaled(control,c.Left,c.Top);
                        }
                    }
                }
                b.Save(args[1],ImageFormat.Png);
            }
            f.Close();
        }
    }
}
