using Godot;

namespace StsLab;

internal static class PanelPointer
{
    // WindowInput delivers raw window pixels before Viewport localizes the event.
    // Transform once through the same viewport and canvas that rendered the panel.
    public static bool Contains(Window window, Control panel, Vector2 position)
    {
        if (!panel.IsInsideTree() || !panel.IsVisibleInTree()) return false;
        return Contains(window.GetFinalTransform(), panel.GetGlobalTransformWithCanvas(), panel.Size, position);
    }

    internal static bool Contains(Transform2D viewportToWindow, Transform2D panelToViewport,
        Vector2 size, Vector2 position)
    {
        var transform = viewportToWindow * panelToViewport;
        if (!transform.IsFinite() || Mathf.IsZeroApprox(transform.Determinant())) return false;
        var local = transform.AffineInverse() * position;
        return new Rect2(Vector2.Zero, size).HasPoint(local);
    }
}
