using SkiaSharp;

namespace InkCompanion;

internal record Frame(byte[] Png, byte[] Planes);

internal static class Art
{
    public static byte[] Encode(SKColor[] pixels)
    {
        if (pixels.Length != 400 * 300) throw new ArgumentException("仅支持 400 × 300");
        var buffer = new byte[Protocol.Plane * 2];
        // Row major, MSB first. White = 11, black = 01, chromatic ink = 00.
        for (int i = 0; i < pixels.Length; ++i)
        {
            byte bit = (byte)(128 >> (i & 7));
            int b = i >> 3;
            if (pixels[i] == SKColors.White) buffer[b] |= bit;
            if (pixels[i] == SKColors.White || pixels[i] == SKColors.Black) buffer[b + Protocol.Plane] |= bit;
            else if (pixels[i] != SKColors.Red && pixels[i] != SKColors.Yellow)
                throw new ArgumentException("像素没有量化");
        }
        return buffer;
    }

    public static Frame Render(Options config, Stats stats, Scene scene, DateTime date)
    {
        const int width = 400, height = 300;
        var k = SKColors.Black;
        var w = SKColors.White;
        var accent = config.Yellow ? SKColors.Yellow : SKColors.Red;
        bool night = scene == Scene.Night;
        bool focus = scene == Scene.Focus;
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(bitmap);
        using var ink = new SKPaint { IsAntialias = false };
        using var chinese = SKTypeface.FromFamilyName("Microsoft YaHei", SKFontStyle.Bold);
        using var mono = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold);
        canvas.Clear(w);
        void Rect(int x, int y, int dx, int dy, SKColor? fill = null)
        {
            ink.Color = fill ?? k;
            canvas.DrawRect(x, y, dx, dy, ink);
        }
        void Text(string s, int x, int y, int size, int span, bool center = false, bool code = false, SKColor? fill = null)
        {
            using var font = new SKFont(code ? mono : chinese, size) { Edging = SKFontEdging.Antialias, Subpixel = false };
            ink.Color = fill ?? k;
            while (font.Size > 14 && font.MeasureText(s) > span) font.Size--;
            if (font.MeasureText(s) > span)
            {
                var runes = s.EnumerateRunes().Select(r => r.ToString()).ToList();
                while (runes.Count != 0 && font.MeasureText(string.Concat(runes) + "…") > span) runes.RemoveAt(runes.Count - 1);
                s = string.Concat(runes) + "…";
            }
            var metrics = font.Metrics;
            canvas.DrawText(s, x, MathF.Round(y - (metrics.Ascent + metrics.Descent) / 2), center ? SKTextAlign.Center : SKTextAlign.Left, font, ink);
        }
        void Pix(int x, int y, int zoom, params string[] art)
        {
            for (int j = 0; j < art.Length; ++j)
                for (int i = 0; i < art[j].Length; ++i)
                    if (art[j][i] is '#' or '+' or '.')
                        Rect(x + i * zoom, y + j * zoom, zoom, zoom, art[j][i] == '#' ? k : art[j][i] == '+' ? accent : w);
        }
        void Star(int x, int y)
        {
            Rect(x, y - 5, 3, 13); Rect(x - 5, y, 13, 3);
        }

        Text("工位猫", 16, 23, 21, 115);
        Text(date.ToString("MM.dd") + "  " + new[]{"SUN","MON","TUE","WED","THU","FRI","SAT"}[(int)date.DayOfWeek], 170, 23, 19, 124, code: true);
        Rect(292, 9, 92, 29, accent);
        Text(night ? "已下班" : focus ? "勿打扰" : "上班中", 338, 23, 18, 84, true, false, config.Yellow ? k : w);
        Rect(16, 45, 368, 3);
        int top = night ? 90 : 74;
        if (night)
        {
            Pix(22, 61, 3, "   +++", "  ++", " ++", " ++", " ++   +", "  ++++", "   ++");
            Text("z Z", 130, 75, 20, 55, code: true);
        }
        else
        {
            Pix(22, 65, 3, "    +", " +     +", "   +++", "  +++++", "+ +++++ +", "  +++++", "   +++", " +     +", "    +");
            Star(158, 78);
        }
        if (stats.Level >= 3) Star(23, 108);
        if (stats.Level >= 4) Pix(135,110,3,"   #","  ###"," #####","#######"," #...#"," #.+.#"," #####");
        Pix(46, top, 4,
            " ##                  ##",
            " ###                ###",
            " ##+#              #+##",
            " ##++##############++##",
            " ##...###..##..###...##",
            "##.....#...##...#.....##",
            "##....................##",
            "##....................##",
            "##....................##",
            "##....................##",
            "##....................##",
            "##....................##",
            " ##..................##",
            "  ##................##",
            "   ##################");
        if (stats.Level >= 5) Pix(77,top - 9,3, "     +", "+   +++   +","++ +++++ ++","+++++++++++","###########");
        foreach (var x in new[] { 65, 108 })
        {
            if (night) Pix(x,top+29,3, "#   #"," ### ");
            else if (focus) Pix(x,top+29,3,"#####","  ## ","  ## ");
            else Pix(x,top+27,3," ### ","##.##","#####"," ### ");
        }
        Pix(84,top+38,2, "    ##", "    ##", " #  ##  #", "  ##  ##");
        foreach (var x in new[] { 57, 119 }) Rect(x, top + 42, 12, 5, accent);
        foreach (int y in new[] { top + 36, top + 46 }) { Rect(31,y,22,3); Rect(135,y,22,3); }
        if (night)
        {
            Rect(36,145,117,11); Rect(40,148,109,5,accent);
        }
        else
        {
            Rect(43,124,102,32); Rect(47,128,94,24,accent);
            Text(focus ? "..." : "</>",94,139,21,85,true,true,config.Yellow?k:w);
            if (stats.Level >= 2) Pix(152,135,2,"#######","#++++####","#++++## #","#++++####","#++++#"," ####");
        }
        Rect(16,156,157,4);
        Text($"LV.{stats.Level:D2}", 192, 73, 24, 82, code:true);
        Text(stats.Title, 279, 73, 20, 105);
        Rect(193,96,190,13); Rect(195,98,186,9,w);
        Rect(195,98,stats.Progress*186/100,9,accent);
        Text($"{stats.Progress} / 100 XP",193,128,18,180,code:true);
        Text($"今天 +{stats.Today}    提交 {stats.Commits}",192,154,16,195);
        for (int i = 16; i < 380; i += 13) Rect(i,176,7,2);
        Text(night ? "明早第一步" : focus ? "专注任务" : "今日目标", 17,199,16,160);
        Text(night ? config.Tomorrow : config.Goal,16,231,28,366);
        Rect(16,257,368,2);
        Text("近七天",16,278,15,67);
        Text($"活跃 {stats.Days} 天",80,278,15,93);
        Text($"TOTAL  {stats.Total} XP", 280,278,17,199,true,true);
        canvas.Flush();
        var pixels = bitmap.Pixels;
        for (int i=0; i<pixels.Length; i++)
        {
            var p = pixels[i];
            pixels[i] = p.Red - p.Blue >= 107 ? accent : p.Blue < 165 ? k : w;
        }
        bitmap.Pixels = pixels;
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return new(data.ToArray(), Encode(pixels));
    }
}
