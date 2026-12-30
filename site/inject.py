"""Injects the CLR Launcher tab, home promo and stylesheet into avok4dostudio.ru/index.html.
Idempotent: skips if the CLR-INTEGRATED marker is already present.
"""
import io, os, sys

ROOT = r"/var/www/avok4dostudio.ru"
HERE = os.path.dirname(os.path.abspath(__file__))

def load(name):
    with io.open(os.path.join(HERE, name), encoding="utf-8") as f:
        return f.read()

def main():
    path = os.path.join(ROOT, "index.html")
    with io.open(path, encoding="utf-8") as f:
        html = f.read()
    if "<!-- CLR-INTEGRATED -->" in html:
        print("already integrated")
        return

    css = load("clr-style.css")
    tab_html = load("clr-tab.html")
    js = load("clr-script.js")

    assert "</style>" in html
    html = html.replace("</style>", css + "\n</style>", 1)

    btn = '<button class="tab-btn" data-tab="tab-clr">🟣 CLR Launcher</button>'
    needle = '<button class="tab-btn" data-tab="tab-faq" data-i18n="tab_faq">FAQ</button>'
    assert needle in html, "FAQ tab button not found"
    html = html.replace(needle, needle + btn, 1)

    promo = '''<!-- CLR-INTEGRATED -->
<div class="clr-home-promo">
    <h2>🟣 CLR Launcher — играй с друзьями из avok4do studio</h2>
    <p>Собственный аккаунт CLR, скин в Minecraft, друзья и приглашения играть. Ванила, Fabric/Forge/NeoForge, моды Modrinth, буст ФПС и разбор крашей.</p>
    <a class="clr-btn" href="files/CLRLauncherSetup-v1.0.2.exe" download>⬇ Скачать установщик</a>
    <a class="clr-btn secondary" href="https://github.com/noespaes/CLR-Launcher/releases" target="_blank" rel="noopener">⭐ Релизы GitHub</a>
    <a class="clr-btn secondary" href="#" onclick="openTabById('tab-clr');return false;">Открыть аккаунт CLR</a>
</div>
'''
    # Put promo right after the home hero stats, before the promo-banner / first game card
    anchor = '<div class="promo-banner" id="promoBanner"'
    if anchor in html:
        idx = html.find(anchor)
        line_start = html.rfind('\n', 0, idx) + 1
        html = html[:line_start] + promo + html[line_start:]
    else:
        footer = "<footer>"
        idx = html.find(footer)
        assert idx != -1
        html = html[:idx] + promo + html[idx:]

    # Insert CLR tab content right before the first modal-overlay
    anchor = '<div class="modal-overlay"'
    idx = html.find(anchor)
    assert idx != -1, "modal-overlay not found"
    html = html[:idx] + tab_html + "\n" + html[idx:]

    assert "</body>" in html
    html = html.replace("</body>", "<script>\n" + js + "\n</script>\n</body>", 1)

    with io.open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(html)
    print("integrated, size", len(html))

if __name__ == "__main__":
    main()
