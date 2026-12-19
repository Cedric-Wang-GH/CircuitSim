using System.Windows;
using System.Windows.Media;
using CircuitSim.App.Models;

namespace CircuitSim.App.Services;

public enum SchematicLabelKind
{
    Name,
    Value,
    NodeNumber,
}

public sealed record SchematicLabel(string Text, Rect Rect, double FontSize, SchematicLabelKind Kind);

/// <summary>元件引脚坐标、命中区域、碰撞体积与标签布局的几何计算。</summary>
public static class ComponentGeometry
{
    public const double GridSize = 10;

    /// <summary>导线与元件碰撞体积之间保留的安全间距。</summary>
    public const double CollisionMargin = 4;

    private static readonly Point[] ThreePinLayout =
    {
        new(40, -20),   // 晶体管 C / MOSFET D
        new(-40, 0),    // 晶体管 B / MOSFET G
        new(40, 20),    // 晶体管 E / MOSFET S
    };

    private static readonly Point[] Ne555PinLayout =
    {
        new(-60, -30),  // 1 GND
        new(-60, -10),  // 2 TRIG
        new(-60, 10),   // 3 OUT
        new(-60, 30),   // 4 RESET
        new(60, 30),    // 5 CTRL
        new(60, 10),    // 6 THRES
        new(60, -10),   // 7 DISCH
        new(60, -30),   // 8 VCC
    };

    public static int PinCount(ComponentVisualType type) => type switch
    {
        ComponentVisualType.Ground => 1,
        ComponentVisualType.Npn or ComponentVisualType.Pnp or
            ComponentVisualType.Nmos or ComponentVisualType.Pmos => 3,
        ComponentVisualType.Ne555 => 8,
        _ => 2,
    };

    public static Point GetPinLocal(ComponentVisualType type, int pinIndex) => type switch
    {
        ComponentVisualType.Ground => new Point(0, 0),
        ComponentVisualType.Npn or ComponentVisualType.Pnp or
            ComponentVisualType.Nmos or ComponentVisualType.Pmos => ThreePinLayout[pinIndex],
        ComponentVisualType.Ne555 => Ne555PinLayout[pinIndex],
        _ => pinIndex == 0 ? new Point(-40, 0) : new Point(40, 0),
    };

    public static Point GetPinWorld(SchematicComponent component, int pinIndex)
    {
        Point local = GetPinLocal(component.Type, pinIndex);
        Point rotated = Rotate(local, component.Rotation);
        return new Point(component.X + rotated.X, component.Y + rotated.Y);
    }

    public static Point Rotate(Point point, double degrees)
    {
        double radians = degrees * Math.PI / 180.0;
        double cos = Math.Cos(radians);
        double sin = Math.Sin(radians);
        return new Point(
            point.X * cos - point.Y * sin,
            point.X * sin + point.Y * cos);
    }

    public static Point ToLocal(SchematicComponent component, Point world)
    {
        return Rotate(
            new Point(world.X - component.X, world.Y - component.Y),
            -component.Rotation);
    }

    /// <summary>用于选择/拖拽命中的局部范围（比符号本体略大）。</summary>
    public static Rect GetLocalBounds(ComponentVisualType type) => type switch
    {
        ComponentVisualType.Ground => new Rect(-20, 0, 40, 50),
        ComponentVisualType.Npn or ComponentVisualType.Pnp or
            ComponentVisualType.Nmos or ComponentVisualType.Pmos => new Rect(-50, -50, 100, 100),
        ComponentVisualType.Ne555 => new Rect(-70, -70, 140, 140),
        _ => new Rect(-40, -30, 80, 60),
    };

    /// <summary>碰撞体积中的符号本体局部矩形（不包含引脚和文字标签）。</summary>
    public static Rect GetBodyLocalRect(ComponentVisualType type) => type switch
    {
        ComponentVisualType.Resistor => new Rect(-20, -10, 40, 20),
        ComponentVisualType.Capacitor => new Rect(-10, -20, 20, 40),
        ComponentVisualType.Inductor => new Rect(-20, -10, 40, 10),
        ComponentVisualType.VoltageSource => new Rect(-20, -20, 40, 40),
        ComponentVisualType.CurrentSource => new Rect(-20, -20, 40, 40),
        ComponentVisualType.Switch => new Rect(-20, -20, 40, 20),
        // 接地符号从引脚向下画；碰撞体积从引脚下方开始，保证引脚可以接入导线。
        ComponentVisualType.Ground => new Rect(-20, 10, 40, 30),
        ComponentVisualType.Diode or ComponentVisualType.Led =>
            new Rect(-20, -20, 40, 40),
        ComponentVisualType.Npn or ComponentVisualType.Pnp or
            ComponentVisualType.Nmos or ComponentVisualType.Pmos =>
            new Rect(-20, -20, 40, 40),
        ComponentVisualType.Ne555 => new Rect(-40, -50, 80, 100),
        _ => new Rect(-20, -20, 40, 40),
    };

    public static bool HitTest(SchematicComponent component, Point world) =>
        GetLocalBounds(component.Type).Contains(ToLocal(component, world));

    public static Matrix GetMatrix(SchematicComponent component)
    {
        double radians = component.Rotation * Math.PI / 180.0;
        double cos = Math.Cos(radians);
        double sin = Math.Sin(radians);
        return new Matrix(cos, sin, -sin, cos, component.X, component.Y);
    }

    public static string FormatValue(SchematicComponent component) => component.Type switch
    {
        ComponentVisualType.Resistor => EngineeringUnits.Format(component.Value, "Ω"),
        ComponentVisualType.Capacitor => EngineeringUnits.Format(component.Value, "F"),
        ComponentVisualType.Inductor => EngineeringUnits.Format(component.Value, "H"),
        ComponentVisualType.VoltageSource => EngineeringUnits.Format(component.Value, "V"),
        ComponentVisualType.CurrentSource => EngineeringUnits.Format(component.Value, "A"),
        ComponentVisualType.Switch => component.IsClosed ? "闭合" : "断开",
        ComponentVisualType.Diode => string.IsNullOrWhiteSpace(component.Model) ? "二极管" : component.Model,
        ComponentVisualType.Led => string.IsNullOrWhiteSpace(component.Model) ? "LED" : component.Model,
        ComponentVisualType.Npn => string.IsNullOrWhiteSpace(component.Model) ? "NPN" : component.Model,
        ComponentVisualType.Pnp => string.IsNullOrWhiteSpace(component.Model) ? "PNP" : component.Model,
        ComponentVisualType.Nmos => string.IsNullOrWhiteSpace(component.Model) ? "NMOS" : component.Model,
        ComponentVisualType.Pmos => string.IsNullOrWhiteSpace(component.Model) ? "PMOS" : component.Model,
        ComponentVisualType.Ne555 => string.IsNullOrWhiteSpace(component.Model) ? "NE555" : component.Model,
        _ => string.Empty,
    };

    /// <summary>
    /// 返回元件全部可见标签的位置与大致包围矩形。
    /// 包含名称、数值和引脚旁的节点编号；碰撞体积与绘制共用这一份布局。
    /// </summary>
    public static IReadOnlyList<SchematicLabel> GetLabels(
        SchematicComponent component,
        IReadOnlyDictionary<string, string>? pinNodeLabels)
    {
        var labels = new List<SchematicLabel>();

        if (component.Type == ComponentVisualType.Ground)
        {
            labels.Add(MakeLabel(component.Name, component.X + 20, component.Y - 10, 12, SchematicLabelKind.Name));
        }
        else if (component.Type == ComponentVisualType.Ne555)
        {
            if (component.Rotation % 180 != 0)
            {
                labels.Add(MakeLabel(component.Name, component.X - 120, component.Y - 40, 12, SchematicLabelKind.Name));
                labels.Add(MakeLabel(FormatValue(component), component.X - 120, component.Y - 20, 11, SchematicLabelKind.Value));
            }
            else
            {
                labels.Add(MakeLabel(component.Name, component.X - 30, component.Y - 90, 12, SchematicLabelKind.Name));
                labels.Add(MakeLabel(FormatValue(component), component.X - 30, component.Y - 70, 11, SchematicLabelKind.Value));
            }
        }
        else if (component.Type is ComponentVisualType.Npn or ComponentVisualType.Pnp or
                 ComponentVisualType.Nmos or ComponentVisualType.Pmos)
        {
            if (component.Rotation % 180 != 0)
            {
                labels.Add(MakeLabel(component.Name, component.X + 30, component.Y - 30, 12, SchematicLabelKind.Name));
                labels.Add(MakeLabel(FormatValue(component), component.X + 30, component.Y - 10, 11, SchematicLabelKind.Value));
            }
            else
            {
                labels.Add(MakeLabel(component.Name, component.X - 30, component.Y - 60, 12, SchematicLabelKind.Name));
                labels.Add(MakeLabel(FormatValue(component), component.X - 30, component.Y - 40, 11, SchematicLabelKind.Value));
            }
        }
        else
        {
            bool vertical = component.Rotation % 180 != 0;
            if (vertical)
            {
                labels.Add(MakeLabel(component.Name, component.X + 20, component.Y - 30, 12, SchematicLabelKind.Name));
                labels.Add(MakeLabel(FormatValue(component), component.X + 20, component.Y - 10, 11, SchematicLabelKind.Value));
            }
            else
            {
                labels.Add(MakeLabel(component.Name, component.X - 30, component.Y - 50, 12, SchematicLabelKind.Name));
                labels.Add(MakeLabel(FormatValue(component), component.X - 30, component.Y - 30, 11, SchematicLabelKind.Value));
            }
        }

        if (pinNodeLabels is not null)
        {
            int pins = PinCount(component.Type);
            for (int pin = 0; pin < pins; pin++)
            {
                if (!pinNodeLabels.TryGetValue($"{component.Id}:{pin}", out string? nodeName) ||
                    nodeName == "0")
                {
                    continue;
                }
                Point pinPosition = GetPinWorld(component, pin);
                labels.Add(MakeLabel(nodeName, pinPosition.X + 10, pinPosition.Y - 20, 10, SchematicLabelKind.NodeNumber));
            }
        }

        return labels;
    }

    /// <summary>碰撞体积矩形（未膨胀）。</summary>
    public static List<Rect> GetCollisionRects(
        SchematicComponent component,
        IReadOnlyDictionary<string, string>? pinNodeLabels,
        bool includeMargin = false)
    {
        var rects = new List<Rect>
        {
            TransformLocalRect(component, GetBodyLocalRect(component.Type)),
        };
        foreach (var label in GetLabels(component, pinNodeLabels))
        {
            rects.Add(label.Rect);
        }
        if (includeMargin)
        {
            for (int i = 0; i < rects.Count; i++)
            {
                rects[i] = Inflate(rects[i], CollisionMargin);
            }
        }
        return rects;
    }

    public static Rect Inflate(Rect rect, double amount) =>
        new(rect.X - amount, rect.Y - amount, rect.Width + amount * 2, rect.Height + amount * 2);

    private static Rect TransformLocalRect(SchematicComponent component, Rect local)
    {
        Point p1 = Rotate(new Point(local.Left, local.Top), component.Rotation);
        Point p2 = Rotate(new Point(local.Right, local.Top), component.Rotation);
        Point p3 = Rotate(new Point(local.Right, local.Bottom), component.Rotation);
        Point p4 = Rotate(new Point(local.Left, local.Bottom), component.Rotation);
        double minX = Math.Min(Math.Min(p1.X, p2.X), Math.Min(p3.X, p4.X)) + component.X;
        double maxX = Math.Max(Math.Max(p1.X, p2.X), Math.Max(p3.X, p4.X)) + component.X;
        double minY = Math.Min(Math.Min(p1.Y, p2.Y), Math.Min(p3.Y, p4.Y)) + component.Y;
        double maxY = Math.Max(Math.Max(p1.Y, p2.Y), Math.Max(p3.Y, p4.Y)) + component.Y;
        return new Rect(minX, minY, maxX - minX, maxY - minY);
    }

    private static SchematicLabel MakeLabel(string text, double x, double y, double fontSize, SchematicLabelKind kind)
    {
        return new SchematicLabel(text, new Rect(x, y, MeasureWidth(text, fontSize), fontSize * 1.3), fontSize, kind);
    }

    private static double MeasureWidth(string text, double fontSize)
    {
        double width = 6;
        foreach (char character in text)
        {
            width += character >= 0x2E80 ? fontSize : fontSize * 0.62;
        }
        return width;
    }

    /// <summary>旧版文件使用的引脚到引脚折线（带网格对齐）。</summary>
    public static List<Point> RouteWire(Point start, Point end)
    {
        var points = new List<Point> { start };
        if (Math.Abs(start.X - end.X) > 0.5 && Math.Abs(start.Y - end.Y) > 0.5)
        {
            double midX = Math.Round((start.X + end.X) / 2.0 / GridSize) * GridSize;
            double minX = Math.Min(start.X, end.X);
            double maxX = Math.Max(start.X, end.X);
            midX = Math.Max(minX, Math.Min(maxX, midX));
            points.Add(new Point(midX, start.Y));
            points.Add(new Point(midX, end.Y));
        }
        points.Add(end);
        return points;
    }
}
