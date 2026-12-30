namespace CLR.Launcher.Visuals;

public sealed record VisualSlider(string Key, string Label, double Min, double Max, double Default, string Suffix = "");
public sealed record VisualCombo(string Key, string Label, string[] Options, int Default);
public sealed record VisualModule(
    string Id, string Name, string Desc, string Category, bool DefaultOn, string Icon,
    VisualSlider[]? Sliders = null, VisualCombo[]? Combos = null, bool HasColor = false);

public static class ClrVisualsCatalog
{
    public const string Effects = "effects";
    public const string Hud = "hud";
    public const string Player = "player";

    public static readonly VisualModule[] Modules =
    {
        new("aurora", "Полярное свечение", "Живые аврора-потоки по краям экрана", Effects, true, "🌌",
            new[] { new VisualSlider("intensity", "Интенсивность", 0.1, 1, 0.7),
                    new VisualSlider("speed", "Скорость", 0.2, 2.5, 1.0, "×") }, HasColor: true),
        new("particles", "Парящие частицы", "Мягкие светящиеся частицы над миром", Effects, true, "✦",
            new[] { new VisualSlider("count", "Количество", 6, 42, 22),
                    new VisualSlider("speed", "Скорость", 0.3, 2.5, 1.0, "×") }, HasColor: true),
        new("frame", "Неоновая рамка", "Пульсирующая рамка в стиле CLR", Effects, true, "🔲",
            new[] { new VisualSlider("thickness", "Толщина", 1, 6, 2, " px"),
                    new VisualSlider("speed", "Пульс", 0.3, 2.5, 1.0, "×") }, HasColor: true),
        new("vignette", "Мягкая виньетка", "Кинематографичное затемнение углов", Effects, true, "🌫",
            new[] { new VisualSlider("opacity", "Затемнение", 0.05, 0.8, 0.45) }),
        new("pulse", "Пульс экрана", "Ритмичная световая волна от центра", Effects, false, "💠",
            new[] { new VisualSlider("speed", "Ритм", 0.3, 2.5, 0.8, "×"),
                    new VisualSlider("intensity", "Сила", 0.1, 0.8, 0.4) }, HasColor: true),
        new("stars", "Звёздный дождь", "Мерцающие звёзды на тёмном фоне", Effects, false, "⭐",
            new[] { new VisualSlider("count", "Количество", 8, 48, 20),
                    new VisualSlider("speed", "Мерцание", 0.3, 2.5, 1.0, "×") }),
        new("scanlines", "Сканлайны", "Тонкая ретро-сетка развёртки", Effects, false, "📺",
            new[] { new VisualSlider("opacity", "Прозрачность", 0.05, 0.5, 0.14) }),
        new("chroma", "Хроматические края", "Лёгкий RGB-сдвиг по периметру", Effects, false, "🌈",
            new[] { new VisualSlider("intensity", "Сила", 0.1, 0.8, 0.35) }),
        new("crosshair", "Свечение прицела", "Акцентное кольцо вокруг центра экрана", Effects, false, "🎯",
            new[] { new VisualSlider("size", "Радиус", 20, 130, 52, " px"),
                    new VisualSlider("intensity", "Сила", 0.1, 0.8, 0.45) }, HasColor: true),
        new("grain", "Плёночное зерно", "Деликатная текстура плёнки", Effects, false, "🎞",
            new[] { new VisualSlider("opacity", "Зерно", 0.05, 0.4, 0.12) }),
        new("fog", "Градиентный туман", "Плавная цветовая дымка по низу экрана", Effects, false, "🌫️",
            new[] { new VisualSlider("intensity", "Плотность", 0.1, 0.8, 0.35),
                    new VisualSlider("speed", "Дрейф", 0.2, 2.5, 0.8, "×") }, HasColor: true),
        new("bloom", "Мягкий Bloom", "Дополнительное свечение краёв и HUD", Effects, false, "✨",
            new[] { new VisualSlider("intensity", "Свечение", 0.1, 0.8, 0.4) }, HasColor: true),

        new("watermark", "Водяной знак CLR", "Логотип CLR Launcher в углу экрана", Hud, true, "🟣",
            new[] { new VisualSlider("scale", "Размер", 0.6, 1.6, 1.0, "×") }, HasColor: true),
        new("fps", "FPS-график", "Живой график частоты кадров оверлея", Hud, true, "📈",
            new[] { new VisualSlider("scale", "Размер", 0.6, 1.6, 1.0, "×") }, HasColor: true),
        new("clock", "Часы", "Текущее время", Hud, false, "🕒",
            new[] { new VisualSlider("scale", "Размер", 0.6, 1.6, 1.0, "×") }),
        new("player", "Ник игрока", "Активный ник из лаунчера", Hud, true, "👤",
            new[] { new VisualSlider("scale", "Размер", 0.6, 1.6, 1.0, "×") }),
        new("modulelist", "Список модулей", "ArrayList активных модулей справа", Hud, true, "📋",
            new[] { new VisualSlider("scale", "Размер", 0.6, 1.6, 0.9, "×") },
            new[] { new VisualCombo("sort", "Сортировка", new[] { "По имени", "По категории" }, 0) }),
        new("status", "Статус CLR Visuals", "Индикатор активности и темы", Hud, true, "💠",
            new[] { new VisualSlider("scale", "Размер", 0.6, 1.6, 0.9, "×") }),
        new("hotkey", "Подсказка Shift", "Напоминание о правом Shift", Hud, true, "⌨",
            new[] { new VisualSlider("scale", "Размер", 0.6, 1.6, 0.9, "×") }),
        new("notifications", "Уведомления", "Всплывающие события модулей", Hud, true, "🔔",
            new[] { new VisualSlider("scale", "Размер", 0.6, 1.6, 1.0, "×") }),

        new("target_hud", "TargetHUD", "Ник, ХП, броня и дистанция цели под прицелом", Player, true, "🎯",
            new[] { new VisualSlider("target_scale", "Размер панели", 0.7, 1.5, 1.0, "×") }, HasColor: true),
        new("name_tags", "Имена над игроками", "Ник, полоса ХП и броня над каждым игроком", Player, true, "👥",
            new[] { new VisualSlider("range", "Дальность", 10, 48, 40, " бл.") }, HasColor: true),
        new("armor_hud", "Броня игрока", "4 слота брони с прочностью и суммой защиты", Player, true, "🛡",
            new[] { new VisualSlider("scale", "Размер", 0.7, 1.5, 1.0, "×") }, HasColor: true),
        new("health_hud", "Полоса здоровья", "Стилизованное ХП рядом с хотбаром", Player, true, "❤",
            new[] { new VisualSlider("scale", "Размер", 0.7, 1.5, 1.0, "×") }, HasColor: true),
        new("hit_marker", "Хитмаркер", "Вспышка при попадании по сущности", Player, true, "✕",
            new[] { new VisualSlider("duration", "Длительность", 80, 600, 230, " мс") }, HasColor: true),
        new("hit_particles", "Урон и частицы", "Всплывающие цифры урона над целью", Player, true, "💥",
            new[] { new VisualSlider("size", "Размер", 0.7, 1.5, 1.0, "×") }, HasColor: true),
        new("target_circle", "Кольцо цели", "Светящееся кольцо вокруг сущности в прицеле", Player, false, "⭕",
            new[] { new VisualSlider("radius", "Радиус", 14, 48, 26, " px") }, HasColor: true),
        new("attack_indicator", "Индикатор атаки", "Откат удара под прицелом", Player, true, "⚔",
            null, HasColor: true),
    };

    public static readonly Dictionary<string, WidgetLayout> DefaultLayouts = new()
    {
        ["watermark"]  = new WidgetLayout { X = 0.02, Y = 0.03, Scale = 1.0 },
        ["fps"]        = new WidgetLayout { X = 0.02, Y = 0.11, Scale = 1.0 },
        ["clock"]      = new WidgetLayout { X = 0.02, Y = 0.24, Scale = 1.0 },
        ["player"]     = new WidgetLayout { X = 0.02, Y = 0.30, Scale = 1.0 },
        ["modulelist"] = new WidgetLayout { X = 0.80, Y = 0.06, Scale = 0.9 },
        ["status"]     = new WidgetLayout { X = 0.81, Y = 0.90, Scale = 0.9 },
        ["hotkey"]     = new WidgetLayout { X = 0.38, Y = 0.94, Scale = 0.9 },
        ["notifications"] = new WidgetLayout { X = 0.72, Y = 0.78, Scale = 1.0 },
    };

    public static readonly Dictionary<string, (string Name, string Primary, string Secondary)> Themes = new()
    {
        ["Violet"]  = ("Фиолетовый неон", "#7D5CFF", "#4CC9FF"),
        ["Pink"]    = ("Розовая волна", "#FF5DA2", "#8A6BFF"),
        ["Emerald"] = ("Изумруд", "#37E6A8", "#4CC9FF"),
        ["Sunset"]  = ("Закат", "#FF8A5B", "#FF4FA3"),
    };
}
