using System.Numerics;

namespace Blueprint.Rendering;

enum CommsArtwork { Signal, Relay, GroundConnect }

static class CommsDiagram
{
    public static bool Used(SpecBlock b) => b.Kind == PartSpecKind.Communications && (b.Format == 0 || b.CommsStandard.HasValue);

    const float StandardStatsWidth = .61f;
    public static float ValueColumn(bool standard) => (standard ? StandardStatsWidth : 1f) * .59f;

    public static float Layout(PerformanceData data, SpecBlock b, float width, int font,
        Action<string, Vector2, int>? text = null, Action<Vector2, Vector2, float>? stroke = null, Action<string, Vector2, int>? heading = null, Action<float,float,float>? band = null)
    {
        bool standard = b.CommsStandard == true;
        float headerArt = Math.Min(width * .23f, font * 4.5f);
        float headerWidth = standard ? width : width - headerArt - 8;
        float y = 0;
        void Write(string value, float left, float space, int size, ref float top, bool header = false)
        {
            foreach (var line in AnnotationText.Wrap(value, Math.Max(1, (int)(space / NativeText.MonoWidth(size))), 512))
            {
                (header ? heading ?? text : text)?.Invoke(line, new(left, top), size);
                top += size * 1.35f;
            }
        }
        if (b.Shows(SpecField.Name)) Write(SpecMetrics.Title(data,b), 0, b.Reference ? width : headerWidth, font + 2, ref y, true);
        float artTop = 0;
        if (b.Reference)
        {
            float start = y;
            var lines = AnnotationText.Wrap(SpecMetrics.Basis(data,b), Math.Max(1,(int)((headerWidth - font) / NativeText.MonoWidth(font))),512);
            float height = Math.Max(lines.Length * 1.35f + .35f, standard ? 0 : 2.6f) * font;
            float bandHeight = (lines.Length * 1.35f + .35f) * font;
            float bandTop = start + (height - bandHeight) / 2;
            float bandWidth = lines.Max(s => s.Length) * NativeText.MonoWidth(font) + font;
            band?.Invoke(bandTop, bandTop + bandHeight, bandWidth);
            y += (height - lines.Length * 1.35f * font) / 2 + font * .15f;
            foreach (string line in lines)
            {
                (heading ?? text)?.Invoke(line,new(font*.5f,y),font);
                y += font * 1.35f;
            }
            artTop = start + (height - font*2.4f)/2;
            y = start + height;
        }
        else
        {
            y = Math.Max(y, standard ? 0 : font*2.6f) + font*.35f;
            stroke?.Invoke(new(0,y), new(width,y), .8f);
        }
        if (!standard && stroke != null)
            Draw(b.CommsArt, new(width-headerArt, artTop, headerArt, font*2.4f), true, font, stroke);
        float top = y += font * .55f;
        float stats = standard ? width * StandardStatsWidth : width;
        float valueX = width * ValueColumn(standard);
        var rows = SpecMetrics.Rows(data,b);
        if (!standard)
            valueX = b.SharedValueStart is { } shared ? Math.Max(valueX,shared) :
                PerformancePainting.ValueStart(rows,width,valueX,font);
        foreach (var row in rows)
        {
            float a = y, z = y;
            Write(row.Label, 0, stats*.56f, font, ref a);
            Write(row.Text ?? PerformancePainting.Value(row.Vacuum,row.Unit), valueX, stats - valueX, font, ref z);
            y = Math.Max(a,z) + font*.22f;
            if (row == rows[^1]) { y -= font * .57f; break; }
            stroke?.Invoke(new(0,y), new(stats,y), .35f);
            y += font*.25f;
        }
        if (standard)
        {
            y = Math.Max(y, top + font*5.5f);
            float split = stats + width*.025f;
            stroke?.Invoke(new(split,top), new(split,y), .65f);
            if (stroke != null) Draw(b.CommsArt, new(split+6,top,width-split-8,y-top), false, font, stroke);
        }
        return y;
    }

    internal static void Stroke(Canvas canvas, Vector2 start, Vector2 end, float weight, Vector3? color = null)
    {
        var delta = end - start;
        float length = delta.LengthSquared();
        float radius = weight/2 + .5f;
        for (int y=(int)MathF.Floor(Math.Min(start.Y,end.Y)-radius); y<=Math.Max(start.Y,end.Y)+radius; y++)
        for (int x=(int)MathF.Floor(Math.Min(start.X,end.X)-radius); x<=Math.Max(start.X,end.X)+radius; x++)
        {
            var offset = new Vector2(x,y)-start;
            float t = length == 0 ? 0 : Math.Clamp(Vector2.Dot(offset,delta)/length,0,1);
            float coverage = radius - (offset-t*delta).Length();
            if (coverage <= 0) continue;
            if (color is { } tint) canvas.Color(x,y,tint,coverage);
            else canvas.Ink(x,y,coverage);
        }
    }

    internal static void Draw(CommsArtwork role, Box area, bool compact, int font, Action<Vector2,Vector2,float> stroke)
    {
        Box bounds = role switch { CommsArtwork.Relay => new(-51,-41,102,82),
            CommsArtwork.GroundConnect => new(-30,-41,136,90), _ => new(-11,-30,39,37) };
        float scale = Math.Min(area.Width/bounds.Width,area.Height/bounds.Height);
        float left = compact ? area.Right - scale*bounds.Width : area.Center.X - scale*bounds.Width/2;
        var fit = Matrix3x2.CreateTranslation(-bounds.X,-bounds.Y) * Matrix3x2.CreateScale(scale) *
            Matrix3x2.CreateTranslation(left,area.Center.Y-scale*bounds.Height/2);
        var local = Matrix3x2.Identity;
        void Path(params Vector2[] points)
        {
            var matrix = local * fit;
            for (int i=1;i<points.Length;i++)
                stroke(Vector2.Transform(points[i-1],matrix),Vector2.Transform(points[i],matrix),
                    Math.Max(1, font * (compact ? 1.25f : 1.5f) / 16));
        }
        void Curve(Vector2 a,Vector2 b,Vector2 c)
        {
            var last = a;
            for(int i=1;i<=16;i++)
            {
                float t=i/16f;
                var next=(1-t)*(1-t)*a+2*(1-t)*t*b+t*t*c;
                Path(last,next); last=next;
            }
        }
        void Circle(Vector2 center,float radius)
        {
            var points = new Vector2[65];
            for(int i=0;i<points.Length;i++) points[i]=center+radius*new Vector2(MathF.Cos(i*MathF.Tau/64),MathF.Sin(i*MathF.Tau/64));
            Path(points);
        }
        void Waves(float x,float height,float bend) => Curve(new(x,-height),new(x+bend,0),new(x,height));
        if (role == CommsArtwork.Signal)
        {
            local=Matrix3x2.CreateRotation(-32*MathF.PI/180);
            for(float r=.5f;r<=2.5f;r+=.5f) Circle(new(-6,0),r);
            Waves(2,7,5); Waves(10,13,9); Waves(19,18,11);
            return;
        }
        var satellite=Matrix3x2.CreateScale(.82f)*Matrix3x2.CreateRotation(32*MathF.PI/180);
        for(int side=0;side<2;side++)
        {
            local=Matrix3x2.CreateRotation(side*MathF.PI)*satellite;
            Path(new(-8,-50),new(8,-50),new(8,-21),new(-8,-21),new(-8,-50));
            Path(new(0,-50),new(0,-21)); Path(new(-8,-31),new(8,-31)); Path(new(-8,-41),new(8,-41));
            Path(new(-3,-16),new(-3,-21),new(3,-21),new(3,-16));
            Path(new(-4,-16),new(4,-16)); Curve(new(4,-16),new(12,-16),new(12,-8));
            Path(new(12,-8),new(12,8)); Curve(new(12,8),new(12,16),new(4,16));
        }
        local=satellite;
        Path(new(-6,-13),new(5,-13)); Curve(new(-9,8),new(-2,14),new(7,9));
        bool relay = role == CommsArtwork.Relay;
        void Emit(float angle,Vector2 origin)
        {
            local=Matrix3x2.CreateScale(relay?.86f:.77f)*Matrix3x2.CreateRotation(angle*MathF.PI/180)*Matrix3x2.CreateTranslation(origin);
            Waves(11,8,7); Waves(21,14,11); Waves(33,21,15);
        }
        Emit(relay?12:14,relay?new(9,0):new(12,2));
        if (relay) { Emit(192,new(-10,-3)); return; }
        local=Matrix3x2.CreateScale(.68f)*Matrix3x2.CreateTranslation(77,20);
        Circle(Vector2.Zero,39);
        Path(new(-27,-27),new(-23,-25),new(-19,-19),new(-25,-14),new(-32,-15),new(-35,-8),new(-38,-7));
        Path(new(9,-37),new(10,-30),new(22,-26),new(25,-19),new(14,-17),new(11,-11),new(21,-8),new(25,0),new(34,-1),new(38,3));
        Path(new(-24,17),new(-16,13),new(-7,18),new(-1,16),new(4,24),new(0,34),new(-7,38),new(-15,33),new(-14,25),new(-23,23),new(-24,17));
    }
}
