using System.Windows.Forms;

namespace CustomComponents;

/// <summary>Area of a form that is painted directly by the graphics card. Windows Forms must not draw anything on it.</summary>
public class GpuView : Control
{
    public GpuView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, false);
        TabStop = false;
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        // Keep the last frame
    }
}
