namespace CLR.Launcher.Services;

public sealed record AchievementDef(string Id, string Icon, string Title, string Desc, string Hint, int Goal = 1);

public static class AchievementService
{
    public static readonly AchievementDef[] All =
    {
        new("setup", "🎬", "Добро пожаловать", "Пройдена первая настройка CLR Launcher", "Завершите стартовую настройку"),
        new("first_launch", "🚀", "Первый полёт", "Запущена первая игра через CLR Launcher", "Нажмите «▶ ИГРАТЬ»"),
        new("clr_account", "🟣", "Свой в команде", "Выполнен вход в аккаунт CLR", "Войдите на вкладке «Аккаунт CLR»"),
        new("visuals", "✨", "CLR Visuals", "Включены фирменные визуалы", "Включите CLR Visuals на главной"),
        new("visuals_editor", "✏", "Художник интерфейса", "Открыт редактор HUD CLR Visuals", "В игре: Правый Shift → Редактор HUD"),
        new("visuals_profile", "📁", "Свой стиль", "Сохранён профиль CLR Visuals", "Правый Shift → Профили → Сохранить"),
        new("brand_pack", "🎨", "Фирменный стиль", "Панорама и логотип CLR Launcher заменены в игре", "Запустите игру с включённым бренд-паком"),
        new("mods_first", "🧩", "Первый мод", "Установлен первый мод с Modrinth", "Установите любой мод на вкладке «Моды»"),
        new("mods_ten", "📦", "Коллекционер", "Установлено 10 модов", "Установите модов больше", 10),
        new("fps_boost", "⚡", "Турбо", "Применён Буст ФПС", "Нажмите «⚡ Буст ФПС» на главной"),
        new("loader_fabric", "🧵", "Fabric", "Установлен лоадер Fabric", "Выберите версию Fabric"),
        new("loader_forge", "⚒", "Forge", "Установлен лоадер Forge", "Выберите версию Forge"),
        new("loader_neoforge", "💠", "NeoForge", "Установлен лоадер NeoForge", "Выберите версию NeoForge"),
        new("explorer", "🗺", "Исследователь", "Открыты все разделы лаунчера", "Посетите все вкладки", 8),
        new("launch_5", "🔥", "Постоянный игрок", "Игра запущена 5 раз", "Запустите игру 5 раз", 5),
        new("settings", "⚙", "Тонкая настройка", "Настройки сохранены вручную", "Нажмите «Сохранить настройки»"),
    };

    public static AchievementDef? ById(string id) => All.FirstOrDefault(a => a.Id == id);

    public static bool Unlock(Dictionary<string, string> store, string id)
    {
        if (!All.Any(a => a.Id == id) || store.ContainsKey(id)) return false;
        store[id] = DateTime.Now.ToString("dd.MM.yyyy HH:mm");
        return true;
    }
}
