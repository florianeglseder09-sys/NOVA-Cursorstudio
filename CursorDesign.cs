namespace NOVACursors;

public class CursorDesign
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Neuer Cursor";
    public string ImagePath { get; set; } = "";
    public string Category { get; set; } = "Standard";
    public double HotspotX { get; set; } = 0.0;
    public double HotspotY { get; set; } = 0.0;
    public int SizeLevel { get; set; } = 3;
    public bool IsWindowsDefault { get; set; } = false;
    public bool IsFavorite { get; set; } = false;
    public bool IsRemembered { get; set; } = false;
    public bool IsAnimated { get; set; } = false;
    public int UsageCount { get; set; } = 0;
}
