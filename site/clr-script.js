/* ===== CLR Accounts (site frontend) ===== */
(function () {
    const $ = id => document.getElementById(id);
    const KEY = 'clr_token';
    let token = localStorage.getItem(KEY) || '';
    let state = null;

    window.openTabById = function (id) {
        const btn = document.querySelector('.tab-btn[data-tab="' + id + '"]');
        if (btn) btn.click();
    };

    function status(el, text, ok) {
        if (!el) return;
        el.textContent = text || '';
        el.className = 'clr-status' + (ok ? ' ok' : '');
    }

    async function api(action, payload) {
        const resp = await fetch('/clr/?action=' + encodeURIComponent(action), {
            method: 'POST',
            headers: Object.assign({ 'Content-Type': 'application/json' }, token ? { 'Authorization': 'Bearer ' + token } : {}),
            body: JSON.stringify(payload || {})
        });
        const data = await resp.json().catch(() => ({}));
        if (!resp.ok || data.ok === false) throw new Error(data.error || ('HTTP ' + resp.status));
        return data;
    }

    function render() {
        const logged = !!(state && state.profile && token);
        $('clrAuthCard').style.display = logged ? 'none' : '';
        $('clrProfileCard').style.display = logged ? '' : 'none';
        $('clrSocial').style.display = logged ? '' : 'none';
        if (!logged) return;
        const p = state.profile;
        $('clrNick').textContent = '🟣 ' + p.username;
        $('clrProfileInfo').textContent = p.statusText + ' · скин: ' + (p.hasSkin ? (p.skinModel === 'slim' ? 'Alex' : 'Steve') : 'стандартный') + ' · друзей: ' + (state.friends || []).length;
        $('clrAvatar').src = p.hasSkin ? p.skinUrl : '';
        $('clrAvatar').style.display = p.hasSkin ? '' : 'none';

        const fl = $('clrFriendsList');
        fl.innerHTML = '';
        if (!state.friends || !state.friends.length) {
            fl.innerHTML = '<li>Пока нет друзей. Добавьте игрока по нику CLR.</li>';
        } else {
            state.friends.forEach(f => {
                const li = document.createElement('li');
                const info = document.createElement('div');
                const name = document.createElement('b');
                name.textContent = '🟣 ' + f.username;
                const sub = document.createElement('small');
                sub.textContent = f.statusText;
                info.appendChild(name); info.appendChild(sub);
                const btn = document.createElement('button');
                btn.className = 'clr-btn clr-mini';
                btn.textContent = 'Пригласить';
                btn.onclick = () => clrInvite(f.uuid, f.username);
                li.appendChild(info); li.appendChild(btn);
                fl.appendChild(li);
            });
        }

        const rl = $('clrRequestsList');
        rl.innerHTML = '';
        if (!state.requests || !state.requests.length) {
            rl.innerHTML = '<li>Входящих запросов нет.</li>';
        } else {
            state.requests.forEach(r => {
                const li = document.createElement('li');
                const info = document.createElement('div');
                const title = document.createElement('b');
                title.textContent = r.type === 'invite' ? '🎮 Играть: ' + (r.server || 'сервер не указан') : '🤝 Запрос в друзья';
                const sub = document.createElement('small');
                sub.textContent = r.type === 'invite' ? ('MC ' + (r.version || '—')) : 'Хочет добавить вас в друзья';
                info.appendChild(title); info.appendChild(sub);
                const box = document.createElement('div');
                const ok = document.createElement('button');
                ok.className = 'clr-btn clr-mini'; ok.textContent = '✓';
                ok.onclick = () => clrRespond(r, true);
                const no = document.createElement('button');
                no.className = 'clr-btn secondary clr-mini'; no.textContent = '✕';
                no.onclick = () => clrRespond(r, false);
                box.appendChild(ok); box.appendChild(no);
                li.appendChild(info); li.appendChild(box);
                rl.appendChild(li);
            });
        }
    }

    async function refresh() {
        if (!token) { state = null; render(); return; }
        try { state = await api('me'); render(); }
        catch (e) { token = ''; localStorage.removeItem(KEY); state = null; render(); }
    }

    window.clrAuth = async function (register) {
        const user = ($('clrUser').value || '').trim();
        const pass = $('clrPass').value || '';
        const email = ($('clrEmail').value || '').trim();
        status($('clrStatus'), register ? 'Создаю аккаунт...' : 'Вхожу...');
        try {
            const d = await api(register ? 'register' : 'login', { username: user, password: pass, email });
            token = d.token;
            localStorage.setItem(KEY, token);
            $('clrPass').value = '';
            status($('clrStatus'), 'Готово!', true);
            await refresh();
        } catch (e) { status($('clrStatus'), '✗ ' + e.message); }
    };

    window.clrLogout = async function () {
        try { await api('logout'); } catch (e) { }
        token = ''; localStorage.removeItem(KEY); state = null;
        status($('clrProfileStatus'), 'Вы вышли из CLR.');
        render();
    };

    function readPng(file) {
        return new Promise((resolve, reject) => {
            const fr = new FileReader();
            fr.onload = () => resolve(String(fr.result).split(',')[1] || '');
            fr.onerror = reject;
            fr.readAsDataURL(file);
        });
    }

    window.clrUploadSkin = async function (input) {
        const file = input.files && input.files[0];
        if (!file) return;
        status($('clrProfileStatus'), 'Загружаю скин...');
        try {
            const b64 = await readPng(file);
            const d = await api('set_skin', { pngBase64: b64, skinModel: (state && state.profile && state.profile.skinModel) || 'classic' });
            await refresh();
            status($('clrProfileStatus'), '✓ Скин обновлён! Откройте CLR Launcher, чтобы увидеть его в игре.', true);
        } catch (e) { status($('clrProfileStatus'), '✗ ' + e.message); }
        input.value = '';
    };

    window.clrSetSkin = async function (png, slim) {
        try {
            const d = await api('set_skin', { pngBase64: png || '', skinModel: slim ? 'slim' : 'classic' });
            await refresh();
            status($('clrProfileStatus'), '✓ Модель скина обновлена: ' + (slim ? 'Alex' : 'Steve'), true);
        } catch (e) { status($('clrProfileStatus'), '✗ ' + e.message); }
    };

    window.clrAddFriend = async function () {
        const nick = ($('clrFriendNick').value || '').trim();
        if (!nick) return;
        status($('clrSocialStatus'), 'Отправляю запрос...');
        try {
            const d = await api('friend_request', { username: nick });
            $('clrFriendNick').value = '';
            await refresh();
            status($('clrSocialStatus'), d.message || 'Запрос отправлен.', true);
        } catch (e) { status($('clrSocialStatus'), '✗ ' + e.message); }
    };

    window.clrInvite = async function (uuid, nick) {
        const server = ($('clrInviteServer').value || '').trim();
        status($('clrSocialStatus'), 'Отправляю приглашение ' + nick + '...');
        try {
            const d = await api('invite_friend', { friendUuid: uuid, server: server, version: '' });
            status($('clrSocialStatus'), d.message || 'Приглашение отправлено.', true);
        } catch (e) { status($('clrSocialStatus'), '✗ ' + e.message); }
    };

    window.clrRespond = async function (r, accept) {
        try {
            await api(r.type === 'invite' ? 'respond_invite' : 'respond_friend', { id: r.id, accept: !!accept });
            await refresh();
            status($('clrSocialStatus'), accept ? '✓ Принято' : 'Отклонено', accept);
        } catch (e) { status($('clrSocialStatus'), '✗ ' + e.message); }
    };

    document.addEventListener('DOMContentLoaded', refresh);
})();
