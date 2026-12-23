using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VoodooClick {
 internal static class VoodooStyle {
    public static Color ColorOf(string hex){return ColorTranslator.FromHtml("#"+hex);}
    public static readonly Color Ink=ColorOf("2C201A"), Paper=ColorOf("DFDAC8"), Field=ColorOf("FAF8F0"),
        Espresso=ColorOf("30211C"), Cream=ColorOf("FCF1D8"), Stats=ColorOf("D3CAB4");
    public static Font Type(float pixels,bool bold=false){
        return new Font("Trebuchet MS",pixels*.75f,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Point);
    }
 }
 internal sealed class SolidBand : Panel {
    internal SolidBand(){
        DoubleBuffered=true;
        ResizeRedraw=true;
    }
 }
 internal sealed class EnamelButton : Button {
    readonly Color[] palette;
    bool down,hover;
    public EnamelButton(string label,string a,string b,string c) {
        palette=Array.ConvertAll(new[]{a,b,c},VoodooStyle.ColorOf);
        Text=label; Cursor=Cursors.Hand; FlatStyle=FlatStyle.Flat;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw|ControlStyles.Opaque|ControlStyles.OptimizedDoubleBuffer,true);
    }
    protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
    protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
    protected override void OnMouseDown(MouseEventArgs e){down=true;Invalidate();base.OnMouseDown(e);}
    protected override void OnMouseUp(MouseEventArgs e){down=false;Invalidate();base.OnMouseUp(e);}
    protected override void OnEnabledChanged(EventArgs e){down=false;Invalidate();base.OnEnabledChanged(e);}
    static GraphicsPath Bevel(RectangleF r,float d){
        var p=new GraphicsPath();
        p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);
        p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);
        p.CloseFigure();return p;
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.Clear(BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
        float s=Height/46f;var r=new RectangleF(s,s,Width-2*s,Height-3*s);
        using(var path=Bevel(r,10*s))
        using(var fill=new LinearGradientBrush(r,palette[0],palette[2],down?270f:90f)){
            fill.InterpolationColors=new ColorBlend{Colors=new[]{palette[0],palette[1],palette[2],palette[1]},Positions=new[]{0f,.28f,.9f,1f}};
            g.FillPath(fill,path);
            using(var sheen=new SolidBrush(Color.FromArgb(!Enabled?41:hover?24:0,!Enabled?Color.Black:Color.White)))g.FillPath(sheen,path);
        }
        int i=0;
        foreach(string shade in new[]{"764620","FFE4A2","C98A3E","643A13"}){
            using(var line=new Pen(VoodooStyle.ColorOf(shade),s))
            using(var edge=Bevel(r,(10-i*2)*s))g.DrawPath(line,edge);
            r.Inflate(-s,-s); i++;
        }
        var rect=ClientRectangle;if(down)rect.Offset(1,1);
        var flags=TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding;
        if(ForeColor==VoodooStyle.Cream){var shadow=rect;shadow.Offset(1,1);TextRenderer.DrawText(g,Text,Font,shadow,VoodooStyle.Ink,flags);}
        TextRenderer.DrawText(g,Text,Font,rect,Enabled?ForeColor:ControlPaint.Dark(ForeColor,.12f),flags);
        if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Round(r),ForeColor,BackColor);
    }
 }
}

