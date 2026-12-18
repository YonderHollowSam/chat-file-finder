// SPDX-License-Identifier: MPL-2.0
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Forms=System.Windows.Forms;

namespace CodexLaunch;
internal static class Graphite
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    internal static void Apply(Window window)
    {
        FitToArea(window,SystemParameters.WorkArea.Width,SystemParameters.WorkArea.Height);
        window.SourceInitialized+=(_,_)=>{
            var h=new WindowInteropHelper(window).Handle;
            int dark=1,caption=0x101010,foreground=0xF4F4F4;
            DwmSetWindowAttribute(h,20,ref dark,4);
            DwmSetWindowAttribute(h,35,ref caption,4);
            DwmSetWindowAttribute(h,36,ref foreground,4);
        };
    }
    // WPF reports usable space in device-independent pixels. Keep the inner
    // layout at its minimum size on small screens and scale the whole panel.
    internal static void FitToArea(Window window,double width,double height)
    {
        if(double.IsNaN(window.Width) || double.IsNaN(window.Height))return;
        width=Math.Max(300,width-16);height=Math.Max(240,height-12);
        var w=Math.Min(window.Width,width);var h=Math.Min(window.Height,height);
        if((w<window.MinWidth || h<window.MinHeight) && window.Content is FrameworkElement child &&
           child is not System.Windows.Controls.Viewbox){
            var inner=new System.Windows.Controls.Grid{Width=Math.Max(w,window.MinWidth)-18,Height=Math.Max(h,window.MinHeight)-40};
            window.Content=null;
            inner.Children.Add(child);
            window.Content=new System.Windows.Controls.Viewbox{Child=inner,StretchDirection=System.Windows.Controls.StretchDirection.DownOnly};
            window.MinWidth=Math.Min(window.MinWidth,w);
            window.MinHeight=Math.Min(window.MinHeight,h);
        }
        window.Width=w;window.Height=h;
    }
    internal static Forms.ContextMenuStrip Menu()=>new() {
        BackColor=Color.FromArgb(28,28,28),ForeColor=Color.WhiteSmoke,ShowImageMargin=false,
        Renderer=new Forms.ToolStripProfessionalRenderer(new Palette()){RoundedEdges=false}
    };
    sealed class Palette:Forms.ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground=>Color.FromArgb(28,28,28);
        public override Color MenuBorder=>Color.FromArgb(66,66,66);
        public override Color MenuItemSelected=>Color.FromArgb(62,62,62);
        public override Color MenuItemBorder=>MenuItemSelected;
        public override Color MenuItemSelectedGradientBegin=>MenuItemSelected;
        public override Color MenuItemSelectedGradientEnd=>MenuItemSelected;
    }
}
