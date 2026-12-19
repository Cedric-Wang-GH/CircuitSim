using CircuitSim.App.Models;
using CircuitSim.Core;

namespace CircuitSim.App.Services;

/// <summary>一个可在元件库中选择的元件/器件型号。</summary>
public sealed class ComponentDefinition
{
    public required string Key { get; init; }

    public required string Category { get; init; }

    public required string DisplayName { get; init; }

    public required ComponentVisualType Type { get; init; }

    public string Model { get; init; } = string.Empty;

    public required string NamePrefix { get; init; }

    public string Description { get; init; } = string.Empty;

    public string Keywords { get; init; } = string.Empty;

    public double DefaultValue { get; init; }

    public bool DefaultClosed { get; init; } = true;

    public bool UsesValue { get; init; }

    public double SaturationCurrent { get; init; } = 1e-14;

    public double IdealityFactor { get; init; } = 1.0;

    public double BetaForward { get; init; } = 100;

    public double BetaReverse { get; init; } = 1;

    public double ThresholdVoltage { get; init; } = 2.0;

    public double Transconductance { get; init; } = 0.02;

    public double ChannelLengthModulation { get; init; } = 0.02;

    public string ShortLabel => string.IsNullOrEmpty(Model) ? DisplayName : Model;
}

/// <summary>
/// 仿 Multisim / Proteus 的元件分类目录：按元件属性分类，带中文/英文搜索关键字。
/// 器件参数为模型预设，供 NetlistBuilder 写入 Core；不是从专有库复制的数据。
/// </summary>
public static class ComponentLibrary
{
    public static readonly IReadOnlyList<string> Categories = new[]
    {
        "电阻", "电容", "电感", "二极管", "晶体管", "电源", "开关", "IC",
    };

    public static readonly IReadOnlyList<ComponentDefinition> All = BuildCatalog();

    private static IReadOnlyList<ComponentDefinition> BuildCatalog()
    {
        var definitions = new List<ComponentDefinition>
        {
            new()
            {
                Key = "resistor", Category = "电阻", DisplayName = "电阻", Type = ComponentVisualType.Resistor,
                NamePrefix = "R", DefaultValue = 1000, UsesValue = true,
                Description = "固定电阻", Keywords = "resistor resistance ohm 电阻",
            },
            new()
            {
                Key = "capacitor", Category = "电容", DisplayName = "电容", Type = ComponentVisualType.Capacitor,
                NamePrefix = "C", DefaultValue = 1e-6, UsesValue = true,
                Description = "固定电容", Keywords = "capacitor capacitance farad 电容",
            },
            new()
            {
                Key = "inductor", Category = "电感", DisplayName = "电感", Type = ComponentVisualType.Inductor,
                NamePrefix = "L", DefaultValue = 1e-3, UsesValue = true,
                Description = "固定电感", Keywords = "inductor inductance henry 电感",
            },
            new()
            {
                Key = "vsource", Category = "电源", DisplayName = "电压源", Type = ComponentVisualType.VoltageSource,
                NamePrefix = "V", DefaultValue = 5, UsesValue = true,
                Description = "独立电压源（引脚1为正）", Keywords = "voltage source vdc battery 电源 电压源",
            },
            new()
            {
                Key = "isource", Category = "电源", DisplayName = "电流源", Type = ComponentVisualType.CurrentSource,
                NamePrefix = "I", DefaultValue = 1e-3, UsesValue = true,
                Description = "独立电流源（从引脚1流向引脚2）", Keywords = "current source idc 电源 电流源",
            },
            new()
            {
                Key = "ground", Category = "电源", DisplayName = "接地", Type = ComponentVisualType.Ground,
                NamePrefix = "GND", Description = "参考地 / 0 V 节点", Keywords = "ground gnd reference 地 接地",
            },
            new()
            {
                Key = "switch", Category = "开关", DisplayName = "开关", Type = ComponentVisualType.Switch,
                NamePrefix = "S", DefaultClosed = true,
                Description = "单刀单掷开关", Keywords = "switch 开关",
            },
            new()
            {
                Key = "diode-1n4148", Category = "二极管", DisplayName = "1N4148 开关二极管",
                Type = ComponentVisualType.Diode, Model = "1N4148", NamePrefix = "D",
                SaturationCurrent = 2.52e-9, IdealityFactor = 1.752,
                Description = "硅开关二极管（约 0.7 V 正向压降）", Keywords = "diode 1n4148 diode 二极管",
            },
            new()
            {
                Key = "diode-1n4007", Category = "二极管", DisplayName = "1N4007 整流二极管",
                Type = ComponentVisualType.Diode, Model = "1N4007", NamePrefix = "D",
                SaturationCurrent = 7.5e-9, IdealityFactor = 1.8,
                Description = "整流二极管", Keywords = "diode rectifier 1n4007 二极管 整流",
            },
            new()
            {
                Key = "diode-1n5819", Category = "二极管", DisplayName = "1N5819 肖特基二极管",
                Type = ComponentVisualType.Diode, Model = "1N5819", NamePrefix = "D",
                SaturationCurrent = 1e-6, IdealityFactor = 1.05,
                Description = "肖特基二极管（较低正向压降）", Keywords = "diode schottky 1n5819 二极管 肖特基",
            },
            new()
            {
                Key = "led-red", Category = "二极管", DisplayName = "红色 LED", Type = ComponentVisualType.Led,
                Model = "LED-RED", NamePrefix = "LED", SaturationCurrent = 1e-20, IdealityFactor = 2.0,
                Description = "红色发光二极管", Keywords = "led red 发光二极管 红色",
            },
            new()
            {
                Key = "led-green", Category = "二极管", DisplayName = "绿色 LED", Type = ComponentVisualType.Led,
                Model = "LED-GREEN", NamePrefix = "LED", SaturationCurrent = 1e-21, IdealityFactor = 2.1,
                Description = "绿色发光二极管", Keywords = "led green 发光二极管 绿色",
            },
            new()
            {
                Key = "led-blue", Category = "二极管", DisplayName = "蓝色 LED", Type = ComponentVisualType.Led,
                Model = "LED-BLUE", NamePrefix = "LED", SaturationCurrent = 1e-22, IdealityFactor = 2.4,
                Description = "蓝色发光二极管", Keywords = "led blue 发光二极管 蓝色",
            },
            new()
            {
                Key = "npn-2n2222", Category = "晶体管", DisplayName = "2N2222 NPN 三极管",
                Type = ComponentVisualType.Npn, Model = "2N2222", NamePrefix = "Q",
                SaturationCurrent = 1.434e-14, BetaForward = 200, BetaReverse = 2,
                Description = "通用 NPN 双极型晶体管（C-B-E）", Keywords = "npn bjt transistor 2n2222 三极管 晶体管",
            },
            new()
            {
                Key = "npn-bc547", Category = "晶体管", DisplayName = "BC547 NPN 三极管",
                Type = ComponentVisualType.Npn, Model = "BC547", NamePrefix = "Q",
                SaturationCurrent = 7.1e-15, BetaForward = 300, BetaReverse = 2,
                Description = "小信号 NPN 双极型晶体管（C-B-E）", Keywords = "npn bjt transistor bc547 三极管 晶体管",
            },
            new()
            {
                Key = "npn-2n3904", Category = "晶体管", DisplayName = "2N3904 NPN 三极管",
                Type = ComponentVisualType.Npn, Model = "2N3904", NamePrefix = "Q",
                SaturationCurrent = 6.734e-15, BetaForward = 200, BetaReverse = 1.5,
                Description = "小信号 NPN 双极型晶体管（C-B-E）", Keywords = "npn bjt transistor 2n3904 三极管 晶体管",
            },
            new()
            {
                Key = "pnp-2n2907", Category = "晶体管", DisplayName = "2N2907 PNP 三极管",
                Type = ComponentVisualType.Pnp, Model = "2N2907", NamePrefix = "Q",
                SaturationCurrent = 1e-14, BetaForward = 150, BetaReverse = 1.5,
                Description = "通用 PNP 双极型晶体管（C-B-E）", Keywords = "pnp bjt transistor 2n2907 三极管 晶体管",
            },
            new()
            {
                Key = "pnp-bc557", Category = "晶体管", DisplayName = "BC557 PNP 三极管",
                Type = ComponentVisualType.Pnp, Model = "BC557", NamePrefix = "Q",
                SaturationCurrent = 1e-14, BetaForward = 250, BetaReverse = 2,
                Description = "小信号 PNP 双极型晶体管（C-B-E）", Keywords = "pnp bjt transistor bc557 三极管 晶体管",
            },
            new()
            {
                Key = "pnp-2n3906", Category = "晶体管", DisplayName = "2N3906 PNP 三极管",
                Type = ComponentVisualType.Pnp, Model = "2N3906", NamePrefix = "Q",
                SaturationCurrent = 1.4e-14, BetaForward = 200, BetaReverse = 1.5,
                Description = "小信号 PNP 双极型晶体管（C-B-E）", Keywords = "pnp bjt transistor 2n3906 三极管 晶体管",
            },
            new()
            {
                Key = "nmos-2n7000", Category = "晶体管", DisplayName = "2N7000 NMOS",
                Type = ComponentVisualType.Nmos, Model = "2N7000", NamePrefix = "M",
                ThresholdVoltage = 2.0, Transconductance = 0.05, ChannelLengthModulation = 0.02,
                Description = "N 沟道增强型 MOSFET（D-G-S）", Keywords = "nmos mosfet 2n7000 cmos 晶体管 场效应管",
            },
            new()
            {
                Key = "nmos-bs170", Category = "晶体管", DisplayName = "BS170 NMOS",
                Type = ComponentVisualType.Nmos, Model = "BS170", NamePrefix = "M",
                ThresholdVoltage = 2.0, Transconductance = 0.08, ChannelLengthModulation = 0.01,
                Description = "N 沟道增强型 MOSFET（D-G-S）", Keywords = "nmos mosfet bs170 cmos 晶体管 场效应管",
            },
            new()
            {
                Key = "pmos-bs250", Category = "晶体管", DisplayName = "BS250 PMOS",
                Type = ComponentVisualType.Pmos, Model = "BS250", NamePrefix = "M",
                ThresholdVoltage = 2.0, Transconductance = 0.02, ChannelLengthModulation = 0.02,
                Description = "P 沟道增强型 MOSFET（D-G-S）", Keywords = "pmos mosfet bs250 cmos 晶体管 场效应管",
            },
            new()
            {
                Key = "ic-ne555", Category = "IC", DisplayName = "NE555 定时器", Type = ComponentVisualType.Ne555,
                Model = "NE555", NamePrefix = "U",
                Description = "555 定时器（8 引脚，行为宏模型）", Keywords = "ne555 555 timer ic 定时器 芯片",
            },
        };
        return definitions;
    }

    public static readonly IReadOnlyList<string> DefaultFavoriteKeys = new[]
    {
        "resistor", "capacitor", "diode-1n4148", "npn-2n2222", "ic-ne555",
    };

    public static ComponentDefinition? FindByKey(string key) =>
        All.FirstOrDefault(definition => string.Equals(definition.Key, key, StringComparison.OrdinalIgnoreCase));

    public static ComponentDefinition? FindModel(ComponentVisualType type, string? model)
    {
        if (!string.IsNullOrWhiteSpace(model))
        {
            var exact = All.FirstOrDefault(definition =>
                definition.Type == type &&
                string.Equals(definition.Model, model, StringComparison.OrdinalIgnoreCase));
            if (exact is not null)
            {
                return exact;
            }
        }
        return All.FirstOrDefault(definition => definition.Type == type);
    }

    public static IEnumerable<ComponentDefinition> Search(
        string? query,
        string? category = null,
        ISet<string>? favorites = null,
        bool favoritesOnly = false)
    {
        string normalized = (query ?? string.Empty).Trim();
        foreach (var definition in All)
        {
            if (!string.IsNullOrWhiteSpace(category) &&
                !string.Equals(definition.Category, category, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (favoritesOnly && (favorites is null || !favorites.Contains(definition.Key)))
            {
                continue;
            }
            if (normalized.Length > 0)
            {
                string haystack = $"{definition.DisplayName} {definition.Model} {definition.Category} {definition.Description} {definition.Keywords} {definition.Key}";
                if (!haystack.Contains(normalized, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }
            yield return definition;
        }
    }

    public static IEnumerable<string> GetCategoriesWithFavorites(ISet<string> favorites)
    {
        foreach (string category in Categories)
        {
            if (All.Any(definition => definition.Category == category))
            {
                yield return category;
            }
        }
    }

    public static SchematicComponent CreateComponent(ComponentDefinition definition, string name) => new()
    {
        Name = name,
        Type = definition.Type,
        Model = definition.Model,
        Value = definition.DefaultValue,
        IsClosed = definition.DefaultClosed,
        Rotation = 0,
    };

    public static ElementType? GetElementType(ComponentVisualType type) => type switch
    {
        ComponentVisualType.Resistor => ElementType.Resistor,
        ComponentVisualType.Capacitor => ElementType.Capacitor,
        ComponentVisualType.Inductor => ElementType.Inductor,
        ComponentVisualType.VoltageSource => ElementType.VoltageSource,
        ComponentVisualType.CurrentSource => ElementType.CurrentSource,
        ComponentVisualType.Switch => ElementType.Switch,
        ComponentVisualType.Diode => ElementType.Diode,
        ComponentVisualType.Led => ElementType.Led,
        ComponentVisualType.Npn => ElementType.Npn,
        ComponentVisualType.Pnp => ElementType.Pnp,
        ComponentVisualType.Nmos => ElementType.Nmos,
        ComponentVisualType.Pmos => ElementType.Pmos,
        ComponentVisualType.Ne555 => ElementType.Ne555,
        _ => null,
    };

    public static void ApplyModel(ComponentDefinition? definition, CircuitElement element)
    {
        if (definition is null)
        {
            return;
        }
        element.Model = definition.Model;
        element.SaturationCurrent = definition.SaturationCurrent;
        element.IdealityFactor = definition.IdealityFactor;
        element.BetaForward = definition.BetaForward;
        element.BetaReverse = definition.BetaReverse;
        element.ThresholdVoltage = definition.ThresholdVoltage;
        element.Transconductance = definition.Transconductance;
        element.ChannelLengthModulation = definition.ChannelLengthModulation;
    }
}
