using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace ClipperZero.App.Tests;

/// <summary>A small window of "some other app" that files can be dragged from and to.</summary>
internal sealed class DragPad : Form
{
    public DragPad()
    {
        Text = "Drag pad";
        TopMost = true;
        AllowDrop = true;
        StartPosition = FormStartPosition.Manual;
        Bounds = new Rectangle(20, 420, 260, 200);
        MouseDown += (_, _) =>
        {
            if (Offer is { } offer) DoDragDrop(offer, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        };
        DragEnter += (_, drag) => drag.Effect = DragDropEffects.Copy;
        DragDrop += (_, drag) => Received = new ReceivedDrop(drag.Data!.GetFormats(), drag.Data.GetData(DataFormats.FileDrop) as string[], drag.Data.GetData(DataFormats.UnicodeText) as string);
    }

    internal sealed record ReceivedDrop(string[] Formats, string[]? Files, string? Text);

    /// <summary>What pressing the mouse on this window starts to drag.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public DataObject? Offer { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ReceivedDrop? Received { get; set; }

    public Point Middle => new(Left + Width / 2, Top + Height / 2 + 10);

    // Never takes the focus from the window under test.
    protected override bool ShowWithoutActivation => true;
}
