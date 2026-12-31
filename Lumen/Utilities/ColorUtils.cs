using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Lumen.Compat;
using Lumen.Component;
using Color = Lumen.Compat.Color;
using UColor = UnityEngine.Color;

namespace Lumen.Utilities;

public static class ColorUtils
{
    public static UColor ToUnityColor(this Color c) => new(c.R,c.G,c.B,c.A); // 有隐式转换这玩意有啥用？
    public static string ColorString(Color c,string content) => $"<color=#{ColorUtility.ToHtmlStringRGBA(c)}>{content}</color>";

    private static readonly Regex ColorTag = new(@"<color=[^>]*>|</color>", RegexOptions.Compiled);
    public static string DetachColorLabel(string key) => string.IsNullOrEmpty(key) ? key : ColorTag.Replace(key, string.Empty);

}
