using Godot;

namespace Game.Godot.UI;

internal readonly record struct ViewportSafeAreaInsets(
	float Left,
	float Top,
	float Right,
	float Bottom)
{
	public static ViewportSafeAreaInsets Zero => new(0f, 0f, 0f, 0f);
}

internal static class SafeAreaInsets
{
	public static ViewportSafeAreaInsets GetViewportInsets(CanvasItem node)
	{
		if (node is null || !node.IsInsideTree())
		{
			return ViewportSafeAreaInsets.Zero;
		}

		var windowSize = DisplayServer.WindowGetSize();
		if (windowSize.X <= 0 || windowSize.Y <= 0)
		{
			return ViewportSafeAreaInsets.Zero;
		}

		var safeArea = DisplayServer.GetDisplaySafeArea();
		if (safeArea.Size.X <= 0 || safeArea.Size.Y <= 0)
		{
			return ViewportSafeAreaInsets.Zero;
		}

		var viewportRect = node.GetViewport().GetVisibleRect();
		if (viewportRect.Size.X <= 0f || viewportRect.Size.Y <= 0f)
		{
			return ViewportSafeAreaInsets.Zero;
		}

		var scaleX = viewportRect.Size.X / windowSize.X;
		var scaleY = viewportRect.Size.Y / windowSize.Y;

		var leftPx = Math.Max(0, safeArea.Position.X);
		var topPx = Math.Max(0, safeArea.Position.Y);
		var rightPx = Math.Max(0, windowSize.X - (safeArea.Position.X + safeArea.Size.X));
		var bottomPx = Math.Max(0, windowSize.Y - (safeArea.Position.Y + safeArea.Size.Y));

		return new ViewportSafeAreaInsets(
			leftPx * scaleX,
			topPx * scaleY,
			rightPx * scaleX,
			bottomPx * scaleY);
	}
}
