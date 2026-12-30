"""Publish CLR Launcher v1.0.4 to avok4dostudio.ru and GitHub Releases (noespaes)."""
import os
import time
import paramiko

PUB = r"C:\Users\Admin\AppData\Local\Temp\opencode\publish_v104"
SETUP_LOCAL = os.path.join(PUB, "CLRLauncherSetup.exe")
LAUNCHER_LOCAL = os.path.join(PUB, "CLR.Launcher.exe")

NOTES = """CLR Launcher v1.0.4 — CLR Visuals на игроке и исправление входа в мир.

## Что скачать
- **CLRLauncherSetup.exe** — анимированный установщик: скачивает портативный лаунчер из этого релиза GitHub, устанавливает, создаёт ярлыки и запускает (рекомендуется).
- **CLR.Launcher.exe** — портативный самодостаточный лаунчер одним файлом, без установки и без .NET.

## Изменения
- **CLR Visuals на игроке (клиентский Fabric-мод, только косметика):**
  - TargetHUD под прицелом: ник, ХП, броня, дистанция и слоты брони цели;
  - имена, полоса ХП и броня над другими игроками;
  - панель брони с прочностью 4 слотов и полоса здоровья рядом с хотбаром;
  - хитмаркер, всплывающий урон, кольцо цели и индикатор отката атаки;
  - всё включается/выключается в ClickGUI (Правый Shift → «⚔ Игрок») и читает общий `clr-visuals.json`.
- Исправлен вход и создание мира при включённых CLR Visuals (оверлей не перехватывает клики мыши).
- Оптимизирован цикл рендера оверлея — FPS в игре не проседает.
- Достижения за игровые действия, фирменная заставка и панорама CLR Visuals Edition, брендовая иконка в установщике и анимации авроры/бликов.

Возможности: Ванила / Fabric / Forge / NeoForge, моды Modrinth с иконками и популярными подборками, CLR-аккаунты со скинами, друзьями и приглашениями, «Буст ФПС», разбор крашей с указанием мода-виновника.

Сайт: https://avok4dostudio.ru · Исходники: https://github.com/noespaes/CLR-Launcher
"""


def connect():
    for a in range(8):
        try:
            c = paramiko.SSHClient()
            c.set_missing_host_key_policy(paramiko.AutoAddPolicy())
            c.connect("vds2.fenst4r.live", username="root",
                      password="gbbbpgybpggg22", timeout=25)
            return c
        except Exception as e:
            print("ssh retry", a, type(e).__name__, flush=True)
            time.sleep(2)
    raise RuntimeError("ssh failed")


def run(c, cmd, timeout=600):
    _, o, e = c.exec_command(cmd, timeout=timeout)
    out = o.read().decode("utf-8", "replace")
    err = e.read().decode("utf-8", "replace")
    print(out[-3000:])
    if err.strip():
        print("STDERR:", err[-600:])
    return out


def main():
    c = connect()
    sftp = c.open_sftp()

    # Free disk space before uploading (~67 MB free on /dev/vda3).
    run(c, "rm -f /var/www/avok4dostudio.ru/files/CLRLauncherSetup-v1.0.3.exe "
          "/root/clr-release/CLR.Launcher.exe /root/clr-release/CLRLauncherSetup.exe")
    print("DISK:", run(c, "df -h / | tail -1").strip())

    print("UPLOAD site setup...", flush=True)
    sftp.put(SETUP_LOCAL, "/var/www/avok4dostudio.ru/files/CLRLauncherSetup-v1.0.4.exe")
    run(c, "sed -i 's/CLRLauncherSetup-v1\\.0\\.3\\.exe/CLRLauncherSetup-v1.0.4.exe/g' "
          "/var/www/avok4dostudio.ru/index.html")

    print("UPLOAD release assets...", flush=True)
    sftp.put(SETUP_LOCAL, "/root/clr-release/CLRLauncherSetup.exe")
    sftp.put(LAUNCHER_LOCAL, "/root/clr-release/CLR.Launcher.exe")
    notes_path = os.path.join(PUB, "notes_v104.md")
    with open(notes_path, "w", encoding="utf-8") as f:
        f.write(NOTES)
    sftp.put(notes_path, "/root/clr-release/notes_v104.md")
    sftp.close()

    print("CREATE RELEASE v1.0.4...", flush=True)
    run(c, "export GH_CONFIG_DIR=/root/.config/gh-clr GIT_CONFIG_GLOBAL=/root/.config/gh-clr/gitconfig; "
          "cd /root/clr-launcher-pub && gh release create v1.0.4 "
          "/root/clr-release/CLRLauncherSetup.exe /root/clr-release/CLR.Launcher.exe "
          "--title 'CLR Launcher v1.0.4' --notes-file /root/clr-release/notes_v104.md 2>&1 | tail -5")

    print("DELETE OLD v1.0.3 RELEASE...", flush=True)
    run(c, "export GH_CONFIG_DIR=/root/.config/gh-clr GIT_CONFIG_GLOBAL=/root/.config/gh-clr/gitconfig; "
          "cd /root/clr-launcher-pub && gh release delete v1.0.3 --yes 2>&1 | tail -3")

    print("VERIFY:", run(c, "export GH_CONFIG_DIR=/root/.config/gh-clr GIT_CONFIG_GLOBAL=/root/.config/gh-clr/gitconfig; "
                            "cd /root/clr-launcher-pub && gh release view v1.0.4 2>&1 | head -20").strip())


if __name__ == "__main__":
    main()
