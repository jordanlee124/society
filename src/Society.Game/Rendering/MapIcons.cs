using System;
using System.Collections.Generic;
using Godot;

namespace Society.Game;

/// <summary>
/// The camp and the people, drawn for this project as vector shapes and rasterised at the size on screen. A pale edge
/// keeps them clear of dark forest and a dark line keeps them clear of grass.
/// </summary>
public sealed class MapIcons
{
    public static readonly MapIcon Camp = new("camp", 128, 92,
        """<ellipse cx="64" cy="66" rx="58" ry="22" fill="#a9824f" opacity="0.75"/>""",
        Tent(26, 18, 0.85) + Tent(80, 16, 0.8) + Tent(50, 30, 1.15));

    public static readonly MapIcon Walker = new("walker", 40, 64, Shadow(20), Body(20, "#d2492a", true));

    public static readonly MapIcon Person = new("person", 40, 64, Shadow(20), Body(20, "#3f74b5", false));

    public static readonly MapIcon Group = new("group", 76, 69,
        Shadow(22) + Shadow(38, 63) + Shadow(54),
        $"""{Body(20, "#d9a036", false)}{Body(56, "#6d8f3c", false)}<g transform="translate(0 5)">{Body(38, "#3f74b5", false)}</g>""");

    private readonly Dictionary<(string Name, int Width), ImageTexture> _textures = [];

    /// <summary>The icon as a texture of this many physical pixels across.</summary>
    public Texture2D Texture(MapIcon icon, int width)
    {
        if (!_textures.TryGetValue((icon.Name, width), out ImageTexture? texture))
        {
            using var image = new Image();
            Error error = image.LoadSvgFromString(icon.Svg, (float)width / icon.Width);
            if (error != Error.Ok)
            {
                throw new InvalidOperationException($"Cannot draw the {icon.Name} icon: {error}.");
            }

            texture = ImageTexture.CreateFromImage(image);
            _textures.Add((icon.Name, width), texture);
        }

        return texture;
    }

    private static string Shadow(int x, int y = 58) => $"""<ellipse cx="{x}" cy="{y}" rx="12" ry="4" fill="#14181d" opacity="0.35"/>""";

    /// <summary>A ridge tent, seen from the front left, with its front peak at a position.</summary>
    private static string Tent(int x, int y, double scale) => FormattableString.Invariant($"""
        <g transform="translate({x} {y}) scale({scale})">
          <path d="M0 0 L24 -9 L42 22 L17 36 Z" fill="#c9a66b"/>
          <path d="M0 0 L17 36 L-20 36 Z" fill="#f2dfb4"/>
          <path d="M-1 12 L6 36 L-10 36 Z" fill="#4a3222"/>
        </g>
        """);

    private static string Body(int x, string tunic, bool strides) => $"""
        <g transform="translate({x} 0)">
          <path d="{(strides ? "M-3 42 L-8 57 M3 42 L9 56" : "M-4 42 L-4 57 M4 42 L4 57")}" stroke-width="6" stroke-linecap="round"/>
          <path d="M-10 44 L-8 25 Q-7 20 0 20 Q7 20 8 25 L10 44 Q0 48 -10 44 Z" fill="{tunic}"/>
          <circle cx="0" cy="13" r="8.5" fill="#edc39b"/>
        </g>
        """;
}

/// <param name="Under">Ground and shadows, without an outline.</param>
/// <param name="Shapes">The outlined part.</param>
public sealed record MapIcon(string Name, int Width, int Height, string Under, string Shapes)
{
    public string Svg => $"""
        <svg xmlns="http://www.w3.org/2000/svg" width="{Width}" height="{Height}" viewBox="0 0 {Width} {Height}">
        {Under}
        <g fill="none" stroke="#fbf3dc" stroke-width="8" stroke-linejoin="round" opacity="0.9">{Halo}</g>
        <g stroke="#2a1d14" stroke-width="2.6" stroke-linejoin="round">{Shapes}</g>
        </svg>
        """;

    private string Halo => Shapes.Replace("stroke-width=\"6\"", "stroke-width=\"12\"");
}
