using System.Windows.Media;

namespace Turbo.App.Controls;

/// <summary>Ícones de traço em grade 24x24, desenhados para o Turbo.</summary>
public static class Icons
{
    private static Geometry G(string data)
    {
        var g = Geometry.Parse(data);
        g.Freeze();
        return g;
    }

    public static Geometry Home { get; } = G("M3 11l9-8 9 8v9a1 1 0 0 1-1 1h-5v-6H9v6H4a1 1 0 0 1-1-1z");
    public static Geometry Bolt { get; } = G("M13 2 4 14h7l-1 8 9-12h-7z");
    public static Geometry Chip { get; } = G("M8 8h8v8H8zM5 5h14v14H5zM9 2v3M15 2v3M9 19v3M15 19v3M2 9h3M2 15h3M19 9h3M19 15h3");
    public static Geometry Monitor { get; } = G("M3 4h18v12H3zM8 20h8M12 16v4");
    public static Geometry History { get; } = G("M3 12a9 9 0 1 0 3-6.7L3 8M3 3v5h5M12 7v5l3 2");
    public static Geometry Download { get; } = G("M12 3v12M7 10l5 5 5-5M4 20h16");
    public static Geometry Card { get; } = G("M2 7h20v10H2zM6 11h5v2H6zM14 12h4");
    public static Geometry Windows { get; } = G("M3 5l8-1v7H3zM13 4l8-1v8h-8zM3 13h8v7l-8-1zM13 13h8v8l-8-1z");
    public static Geometry Gamepad { get; } = G("M6 8h12a4 4 0 0 1 4 4v3a3 3 0 0 1-5.6 1.5L15 14H9l-1.4 2.5A3 3 0 0 1 2 15v-3a4 4 0 0 1 4-4zM7 10.5v3M5.5 12h3M16 11h.01M18 13h.01");
    public static Geometry Broom { get; } = G("M14 4l6 6M4 20l6-8 4 4-8 6zM11 11l3-3");
    public static Geometry Rocket { get; } = G("M5 15c-1 2-1 4-1 5 1 0 3 0 5-1M9 15l-1-4c2-5 6-8 12-8 0 6-3 10-8 12zM15 9h.01");
    public static Geometry Grid { get; } = G("M4 4h6v6H4zM14 4h6v6h-6zM4 14h6v6H4zM14 14h6v6h-6z");
    public static Geometry Search { get; } = G("M11 4a7 7 0 1 0 0 14 7 7 0 0 0 0-14zM21 21l-5-5");
    public static Geometry Star { get; } = G("M12 3l2.7 5.6 6.1.9-4.4 4.3 1 6.1L12 17l-5.4 2.9 1-6.1L3.2 9.5l6.1-.9z");
    public static Geometry Undo { get; } = G("M4 9h10a5 5 0 0 1 0 10H9M4 9l4-4M4 9l4 4");
    public static Geometry Warn { get; } = G("M12 4l9 16H3zM12 10v4M12 17h.01");
    public static Geometry Check { get; } = G("M5 12l5 5 9-10");
    public static Geometry Refresh { get; } = G("M4 12a8 8 0 0 1 14-5l2 2M20 4v5h-5M20 12a8 8 0 0 1-14 5l-2-2M4 20v-5h5");
    public static Geometry Shield { get; } = G("M12 3l8 3v6c0 5-3.5 8-8 9-4.5-1-8-4-8-9V6z");
    public static Geometry Ram { get; } = G("M3 8h18v8H3zM7 16v3M12 16v3M17 16v3M7 11v2M12 11v2M17 11v2");
    public static Geometry Disk { get; } = G("M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6z");
    public static Geometry Play { get; } = G("M7 4l13 8-13 8z");
    public static Geometry Filter { get; } = G("M4 5h16l-6 8v6l-4-2v-4z");
    public static Geometry Clock { get; } = G("M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM12 7v5l3 2");
    public static Geometry Files { get; } = G("M8 3h9l3 3v12H8zM4 7v14h12");
    public static Geometry Lock { get; } = G("M6 11h12v9H6zM9 11V8a3 3 0 0 1 6 0v3");
    public static Geometry Gauge { get; } = G("M4 18a9 9 0 1 1 16 0M12 14l4-5M12 14h.01");
    public static Geometry Globe { get; } = G("M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM3 12h18M12 3c3 3.5 3 14.5 0 18M12 3c-3 3.5-3 14.5 0 18");
    public static Geometry Wifi { get; } = G("M2 8.8a15 15 0 0 1 20 0M5 12.4a10 10 0 0 1 14 0M8.5 15.9a5 5 0 0 1 7 0M12 19.5h.01");
    public static Geometry Pulse { get; } = G("M2 12h4l3-8 5 16 3-8h5");
    public static Geometry Minimize { get; } = G("M5 12h14");
    public static Geometry Maximize { get; } = G("M6 6h12v12H6z");
    public static Geometry Close { get; } = G("M6 6l12 12M18 6L6 18");
}
