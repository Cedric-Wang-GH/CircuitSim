using System.Globalization;
using System.Text.RegularExpressions;

namespace CircuitSim.App.Services;

/// <summary>把 "4.7k" 之类的工程记数法解析为数值，并把数值格式化为带 SI 前缀的字符串。</summary>
public static class EngineeringUnits
{
    private static readonly Regex Pattern = new(
        @"^\s*([+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?)\s*(meg|[pnuµμmkKMGT]?)\s*[A-Za-zΩ]*\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool TryParse(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var match = Pattern.Match(text);
        if (!match.Success)
        {
            return false;
        }
        if (!double.TryParse(
                match.Groups[1].Value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double number))
        {
            return false;
        }

        double multiplier = match.Groups[2].Value switch
        {
            "p" => 1e-12,
            "n" => 1e-9,
            "u" or "µ" or "μ" => 1e-6,
            "m" => 1e-3,
            "k" or "K" => 1e3,
            "M" => 1e6,
            "G" => 1e9,
            "T" => 1e12,
            "meg" => 1e6,
            _ => 1,
        };

        value = number * multiplier;
        return double.IsFinite(value);
    }

    public static string Format(double value, string unit)
    {
        if (double.IsNaN(value))
        {
            return "NaN";
        }
        if (double.IsPositiveInfinity(value))
        {
            return "+∞";
        }
        if (double.IsNegativeInfinity(value))
        {
            return "-∞";
        }
        if (value == 0)
        {
            return string.IsNullOrEmpty(unit) ? "0" : $"0 {unit}";
        }

        double absolute = Math.Abs(value);
        (double factor, string prefix) = absolute switch
        {
            >= 1e9 => (1e9, "G"),
            >= 1e6 => (1e6, "M"),
            >= 1e3 => (1e3, "k"),
            >= 1 => (1, string.Empty),
            >= 1e-3 => (1e-3, "m"),
            >= 1e-6 => (1e-6, "µ"),
            >= 1e-9 => (1e-9, "n"),
            >= 1e-12 => (1e-12, "p"),
            _ => (1e-15, "f"),
        };

        string number = (value / factor).ToString("0.####", CultureInfo.InvariantCulture);
        return string.IsNullOrEmpty(unit) ? $"{number}{prefix}" : $"{number} {prefix}{unit}";
    }
}
