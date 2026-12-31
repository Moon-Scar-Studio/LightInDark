using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Lumen.Compat;


public struct Color
{
    public float R { get; set; }
    public float G { get;set; }
    public float B { get; set; }
    public float A { get; set; }

    public Color(float r,float g,float b,float a = 1f)
    {
        R = r; 
        G = g; 
        B = b; 
        A = a;
    }
    public Color(byte r, byte g, byte b, byte a = 255)
    {
        R = r / 255f;
        G = g / 255f;
        B = b / 255f;
        A = a / 255f;
    }
    public Color(UnityEngine.Color color)
    {
        R = color.r;
        G = color.g;
        B = color.b;
        A = color.a;
    }
    public static implicit operator Color(UnityEngine.Color c) => new(c.r, c.g, c.b, c.a);
    public static implicit operator UnityEngine.Color(Color c) => new(c.R, c.G, c.B, c.A);
    public static Color ImpostorColor { get; private set; } = Palette.ImpostorRed;
    static public Color CrewmateColor { get; private set; } = Palette.CrewmateBlue;
    static public Color Red { get; private set; } = new(1f, 0f, 0f, 1f);
    static public Color Yellow { get; private set; } = new(1f, 1f, 0f, 1f);
    static public Color Green { get; private set; } = new(0f, 1f, 0f, 1f);
    static public Color Cyan { get; private set; } = new(0f, 1f, 1f, 1f);
    static public Color Blue { get; private set; } = new(0f, 0f, 1f, 1f);
    static public Color Magenta { get; private set; } = new(1f, 0f, 1f, 1f);
    static public Color White { get; private set; } = new(1f, 1f, 1f, 1f);
    static public Color Black { get; private set; } = new(0f, 0f, 0f, 1f);
    static public Color Gray { get; private set; } = new(0.5f, 0.5f, 0.5f, 1f);
    static public Color Clear { get; private set; } = new(0f, 0f, 0f, 0f);
}
