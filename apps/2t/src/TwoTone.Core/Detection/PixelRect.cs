namespace TwoTone.Core.Detection;

/// <summary>
/// A rectangle in physical pixels.
/// </summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int CenterX => X + Width / 2;

    public int CenterY => Y + Height / 2;

    public PixelRect Offset(int dx, int dy) => this with { X = X + dx, Y = Y + dy };
}
