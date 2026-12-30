<?php
declare(strict_types=1);

/**
 * CLR Accounts API — avok4dostudio.ru
 * Registration, authentication, skins, friends, game invites and
 * an authlib-injector compatible Yggdrasil endpoint for CLR Launcher.
 * Data is stored in JSON files outside the web root (/var/lib/avok4do/clr).
 */

const CLR_DATA = '/var/lib/avok4do/clr';
const CLR_MEDIA = '/var/www/avok4dostudio.ru/media/clr-skins';
const CLR_BASE = 'https://avok4dostudio.ru';
const CLR_INJECTOR = CLR_BASE . '/clr/api/yggdrasil';

header('Content-Type: application/json; charset=utf-8');
header('Cache-Control: no-store, max-age=0');
header('X-Content-Type-Options: nosniff');
header('Access-Control-Allow-Origin: ' . CLR_BASE);
header('Access-Control-Allow-Headers: Content-Type, Authorization');
header('Access-Control-Allow-Methods: GET, POST, OPTIONS');
if (($_SERVER['REQUEST_METHOD'] ?? 'GET') === 'OPTIONS') { http_response_code(204); exit; }

if (!is_dir(CLR_DATA)) @mkdir(CLR_DATA, 0775, true);
if (!is_dir(CLR_MEDIA)) @mkdir(CLR_MEDIA, 0775, true);

function jout(array $d, int $code = 200): void
{
    http_response_code($code);
    echo json_encode($d, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES);
    exit;
}
function fail(string $msg, int $code = 400): void { jout(['ok' => false, 'error' => $msg], $code); }

function db_read(string $name, $default)
{
    $f = CLR_DATA . '/' . $name . '.json';
    if (!is_file($f)) return $default;
    $s = @file_get_contents($f);
    if ($s === false || $s === '') return $default;
    $d = json_decode($s, true);
    return is_array($d) ? $d : $default;
}
function db_write(string $name, $data): void
{
    $f = CLR_DATA . '/' . $name . '.json';
    $tmp = $f . '.tmp.' . getmypid() . '.' . bin2hex(random_bytes(3));
    $json = json_encode($data, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES | JSON_PRETTY_PRINT);
    if ($json === false || @file_put_contents($tmp, $json, LOCK_EX) === false) fail('Ошибка сохранения данных', 500);
    if (!@rename($tmp, $f)) { @unlink($tmp); fail('Ошибка сохранения данных', 500); }
}
/** Serializes read-modify-write transactions across concurrent requests. */
function transaction(callable $fn)
{
    $lock = fopen(CLR_DATA . '/.lock', 'c');
    if ($lock === false) fail('Хранилище недоступно', 500);
    flock($lock, LOCK_EX);
    try { return $fn(); }
    finally { flock($lock, LOCK_UN); fclose($lock); }
}

function body(): array
{
    $raw = file_get_contents('php://input');
    if ($raw === false || $raw === '') return [];
    $d = json_decode($raw, true);
    return is_array($d) ? $d : [];
}
function str_field(array $b, string $k, int $max = 256): string
{
    return trim(substr((string)($b[$k] ?? ''), 0, $max));
}
function valid_username(string $u): bool { return (bool)preg_match('/^[A-Za-z0-9_]{3,16}$/', $u); }
function clean_nick(string $s): string { return substr(trim($s), 0, 40); }
function token_hash(string $t): string { return hash('sha256', $t); }
function new_token(): string { return bin2hex(random_bytes(32)); }
function find_user_by_name(array $users, string $name): ?array
{
    $lc = mb_strtolower($name, 'UTF-8');
    foreach ($users as $u) {
        if (mb_strtolower((string)($u['username'] ?? ''), 'UTF-8') === $lc) return $u;
    }
    return null;
}
function public_user(array $u, ?array $friends = null, array $requests = []): array
{
    return [
        'uuid' => $u['uuid'],
        'username' => $u['username'],
        'email' => $u['email'] ?? '',
        'skinModel' => $u['skinModel'] ?? 'classic',
        'hasSkin' => !empty($u['skinVersion']),
        'skinUrl' => CLR_BASE . '/media/clr-skins/' . $u['uuid'] . '.png?v=' . (int)($u['skinVersion'] ?? 0),
        'createdAt' => (int)($u['createdAt'] ?? 0),
        'lastSeen' => (int)($u['lastSeen'] ?? 0),
        'playing' => (bool)($u['playing'] ?? false),
        'server' => (string)($u['server'] ?? ''),
        'version' => (string)($u['version'] ?? ''),
        'friendsCount' => $friends !== null ? count($friends) : 0,
        'pendingCount' => count(array_filter($requests, static fn($r) =>
            ($r['to'] ?? '') === ($u['uuid'] ?? '') && ($r['status'] ?? '') === 'pending')),
    ];
}
function auth_user(array $tokens, array $users): array
{
    $t = (string)($_SERVER['HTTP_AUTHORIZATION'] ?? '');
    if (str_starts_with($t, 'Bearer ')) $t = substr($t, 7);
    if ($t === '') $t = str_field($_GET, 'token', 128) ?: str_field($_POST, 'token', 128);
    $h = token_hash($t);
    if (!isset($tokens[$h])) fail('Требуется вход в аккаунт CLR', 401);
    $rec = $tokens[$h];
    if (($rec['expires'] ?? 0) < time()) fail('Сессия истекла, войдите заново', 401);
    $uuid = (string)($rec['uuid'] ?? '');
    if (!isset($users[$uuid])) fail('Аккаунт не найден', 401);
    return [$users[$uuid], $t, $h];
}
function rate_ok(string $bucket, int $max = 25, int $seconds = 300): void
{
    $f = CLR_DATA . '/rate_' . md5($bucket) . '.json';
    $now = time();
    $hits = is_file($f) ? (json_decode((string)@file_get_contents($f), true) ?: []) : [];
    $hits = array_values(array_filter($hits, static fn($t) => ($t + $seconds) > $now));
    if (count($hits) >= $max) fail('Слишком много запросов. Попробуйте через пару минут.', 429);
    $hits[] = $now;
    @file_put_contents($f, json_encode($hits), LOCK_EX);
}
function texture_payload(array $u): string
{
    $textures = [];
    if (!empty($u['skinVersion'])) {
        $textures['SKIN'] = [
            'url' => CLR_BASE . '/media/clr-skins/' . $u['uuid'] . '.png?v=' . (int)$u['skinVersion'],
            'metadata' => ['model' => ($u['skinModel'] ?? 'classic') === 'slim' ? 'slim' : 'classic'],
        ];
    }
    return base64_encode(json_encode(['timestamp' => time() * 1000, 'profileId' => $u['uuid'], 'profileName' => $u['username'], 'textures' => $textures], JSON_UNESCAPED_SLASHES));
}
function ygg_profile(array $u): array
{
    return [
        'id' => $u['uuid'],
        'name' => $u['username'],
        'properties' => [['name' => 'textures', 'value' => texture_payload($u)]],
    ];
}
function ygg_error(string $msg, int $code = 403): void
{
    http_response_code($code);
    echo json_encode(['error' => 'ForbiddenOperationException', 'errorMessage' => $msg], JSON_UNESCAPED_UNICODE);
    exit;
}
function png_dimensions(string $png): ?array
{
    if (!str_starts_with($png, "\x89PNG\r\n\x1a\n")) return null;
    if (strlen($png) < 24 || substr($png, 12, 4) !== 'IHDR') return null;
    $w = unpack('N', substr($png, 16, 4))[1];
    $h = unpack('N', substr($png, 20, 4))[1];
    return [$w, $h];
}

/* ----------------------------- Router ----------------------------- */
$path = parse_url($_SERVER['REQUEST_URI'] ?? '/', PHP_URL_PATH) ?: '/';
$path = rtrim($path, '/');
if (str_starts_with($path, '/clr/api/yggdrasil')) {
    $path = '/clr' . substr($path, strlen('/clr/api/yggdrasil'));
}
$method = $_SERVER['REQUEST_METHOD'] ?? 'GET';
$b = body();

// authlib-injector metadata (must be at the injection URL itself)
if ($path === '/clr/api/yggdrasil' || $path === '/clr') {
    if ($method === 'GET' && ($_GET['action'] ?? '') !== 'me') {
        jout([
            'meta' => [
                'serverName' => 'CLR Accounts',
                'implementationName' => 'CLR Launcher Auth',
                'implementationVersion' => '1.0.0',
                'links' => ['homepage' => CLR_BASE, 'support' => CLR_BASE],
            ],
            'skinDomains' => ['avok4dostudio.ru'],
        ]);
    }
}

// Yggdrasil endpoints (used by authlib-injector in Minecraft)
if (str_starts_with($path, '/clr/authserver/') || str_starts_with($path, '/clr/sessionserver/') || str_starts_with($path, '/clr/api/userprofile/')) {
    if (str_ends_with($path, '/authenticate') && $method === 'POST') {
        $users = db_read('users', []); $tokens = db_read('tokens', []);
        $login = (string)($b['username'] ?? ''); $password = (string)($b['password'] ?? '');
        $u = find_user_by_name($users, $login) ?: find_user_by_name($users, str_field($b, 'email'));
        if (!$u || !password_verify($password, (string)($u['passwordHash'] ?? ''))) ygg_error('Неверный логин или пароль CLR.');
        return transaction(function () use (&$users, &$tokens, $u, $b) {
            $token = new_token(); $client = (string)($b['clientToken'] ?? new_token());
            $tokens[token_hash($token)] = ['uuid' => $u['uuid'], 'clientToken' => $client, 'scope' => 'minecraft', 'expires' => time() + 30 * 86400];
            $users[$u['uuid']]['lastSeen'] = time();
            db_write('tokens', $tokens); db_write('users', $users);
            jout(['accessToken' => $token, 'clientToken' => $client, 'selectedProfile' => ygg_profile($users[$u['uuid']]), 'availableProfiles' => [ygg_profile($users[$u['uuid']])]]);
        });
    }
    if (str_ends_with($path, '/refresh') && $method === 'POST') {
        $users = db_read('users', []); $tokens = db_read('tokens', []);
        $h = token_hash((string)($b['accessToken'] ?? ''));
        if (!isset($tokens[$h])) ygg_error('Недействительный токен.');
        $rec = $tokens[$h];
        if (!empty($b['clientToken']) && $b['clientToken'] !== $rec['clientToken']) ygg_error('Токен привязан к другому клиенту.');
        $uuid = $rec['uuid'];
        if (!isset($users[$uuid])) ygg_error('Аккаунт не найден.');
        return transaction(function () use (&$tokens, $users, $h, $uuid, $rec) {
            unset($tokens[$h]);
            $token = new_token();
            $tokens[token_hash($token)] = ['uuid' => $uuid, 'clientToken' => $rec['clientToken'], 'scope' => 'minecraft', 'expires' => time() + 30 * 86400];
            db_write('tokens', $tokens);
            jout(['accessToken' => $token, 'clientToken' => $rec['clientToken'], 'selectedProfile' => ygg_profile($users[$uuid])]);
        });
    }
    if (str_ends_with($path, '/validate') && $method === 'POST') {
        $tokens = db_read('tokens', []);
        $h = token_hash((string)($b['accessToken'] ?? ''));
        if (!isset($tokens[$h]) || $tokens[$h]['expires'] < time()) ygg_error('Недействительный токен.');
        http_response_code(204); exit;
    }
    if ((str_ends_with($path, '/invalidate') || str_ends_with($path, '/signout')) && $method === 'POST') {
        return transaction(function () use ($b) {
            $tokens = db_read('tokens', []);
            unset($tokens[token_hash((string)($b['accessToken'] ?? ''))]);
            db_write('tokens', $tokens);
            http_response_code(204); exit;
        });
    }
    if (preg_match('#/session/minecraft/profile/([0-9a-fA-F]{32})$#', $path, $m)) {
        $users = db_read('users', []);
        $uuid = strtolower($m[1]);
        if (!isset($users[$uuid])) ygg_error('Профиль не найден.', 404);
        jout(ygg_profile($users[$uuid]));
    }
    if (preg_match('#/userprofile/([0-9a-fA-F]{32})$#', $path, $m)) {
        $users = db_read('users', []);
        $uuid = strtolower($m[1]);
        if (!isset($users[$uuid])) ygg_error('Профиль не найден.', 404);
        $u = $users[$uuid];
        jout(['id' => $uuid, 'name' => $u['username'], 'properties' => [['name' => 'textures', 'value' => texture_payload($u)]]]);
    }
    if (str_ends_with($path, '/session/minecraft/join') && $method === 'POST') {
        $tokens = db_read('tokens', []); $users = db_read('users', []);
        $h = token_hash((string)($b['accessToken'] ?? ''));
        if (!isset($tokens[$h])) ygg_error('Недействительный токен.');
        $uuid = $tokens[$h]['uuid'];
        if (($b['selectedProfile']['id'] ?? '') !== $uuid) ygg_error('Профиль не совпадает.');
        $sessions = db_read('sessions', []);
        $sessions[$b['serverId'] ?? ''] = ['uuid' => $uuid, 'expires' => time() + 600];
        db_write('sessions', $sessions);
        http_response_code(204); exit;
    }
    if (str_ends_with($path, '/hasJoined')) {
        $sid = (string)($_GET['serverId'] ?? ''); $name = (string)($_GET['username'] ?? '');
        $sessions = db_read('sessions', []); $users = db_read('users', []);
        $rec = $sessions[$sid] ?? null;
        if (!$rec || $rec['expires'] < time() || !isset($users[$rec['uuid']]) || $users[$rec['uuid']]['username'] !== $name) jout([]);
        jout(ygg_profile($users[$rec['uuid']]));
    }
    ygg_error('Метод не найден', 404);
}

/* ---------------------- Launcher / site API ----------------------- */
$action = str_field($_GET, 'action', 64) ?: (string)($b['action'] ?? '');

if ($action === 'register') {
    $ip = $_SERVER['REMOTE_ADDR'] ?? 'unknown';
    rate_ok('reg:' . $ip, 10, 600);
    $username = str_field($b, 'username', 32);
    $password = (string)($b['password'] ?? '');
    $email = str_field($b, 'email', 120);
    if (!valid_username($username)) fail('Ник: 3–16 латинских букв, цифр или _.');
    if (strlen($password) < 6 || strlen($password) > 128) fail('Пароль должен быть от 6 до 128 символов.');
    if ($email !== '' && !filter_var($email, FILTER_VALIDATE_EMAIL)) fail('Некорректный e-mail.');
    return transaction(function () use ($username, $password, $email) {
        $users = db_read('users', []);
        if (find_user_by_name($users, $username)) fail('Этот ник уже занят.');
        if ($email !== '') {
            foreach ($users as $u) if (mb_strtolower((string)($u['email'] ?? ''), 'UTF-8') === mb_strtolower($email, 'UTF-8')) fail('Этот e-mail уже зарегистрирован.');
        }
        $uuid = str_replace('-', '', sprintf('%04x%04x%04x%04x%04x%04x%04x%04x',
            random_int(0, 0xffff), random_int(0, 0xffff), random_int(0, 0xffff), random_int(0, 0xffff),
            random_int(0, 0xffff), random_int(0, 0xffff), random_int(0, 0xffff), random_int(0, 0xffff)));
        $users[$uuid] = [
            'uuid' => $uuid, 'username' => $username, 'email' => $email,
            'passwordHash' => password_hash($password, PASSWORD_DEFAULT),
            'skinModel' => 'classic', 'skinVersion' => 0,
            'createdAt' => time(), 'lastSeen' => time(), 'playing' => false,
        ];
        $tokens = db_read('tokens', []);
        $token = new_token();
        $tokens[token_hash($token)] = ['uuid' => $uuid, 'clientToken' => 'clr', 'scope' => 'launcher', 'expires' => time() + 30 * 86400];
        db_write('users', $users); db_write('tokens', $tokens);
        jout(['ok' => true, 'token' => $token, 'injectorUrl' => CLR_INJECTOR, 'profile' => public_user($users[$uuid], [], [])]);
    });
}

if ($action === 'login') {
    rate_ok('login:' . ($_SERVER['REMOTE_ADDR'] ?? 'x'), 25, 300);
    $username = str_field($b, 'username', 120);
    $password = (string)($b['password'] ?? '');
    return transaction(function () use ($username, $password) {
        $users = db_read('users', []);
        $u = find_user_by_name($users, $username);
        if (!$u || !password_verify($password, (string)($u['passwordHash'] ?? ''))) fail('Неверный ник или пароль CLR.', 401);
        $uuid = $u['uuid'];
        $users[$uuid]['lastSeen'] = time();
        $tokens = db_read('tokens', []);
        $token = new_token();
        $tokens[token_hash($token)] = ['uuid' => $uuid, 'clientToken' => 'clr', 'scope' => 'launcher', 'expires' => time() + 30 * 86400];
        db_write('users', $users); db_write('tokens', $tokens);
        jout(['ok' => true, 'token' => $token, 'injectorUrl' => CLR_INJECTOR, 'profile' => public_user($users[$uuid], [], [])]);
    });
}

// Everything below requires a valid CLR session.
return transaction(function () use ($action, $b, $method) {
    $users = db_read('users', []);
    $tokens = db_read('tokens', []);
    [$u, $plainToken] = auth_user($tokens, $users);
    $uuid = $u['uuid'];
    $friends = db_read('friends', []);
    $requests = db_read('requests', []);

    if ($action === 'me' || $action === 'state') {
        $myFriends = $friends[$uuid] ?? [];
        $incoming = array_values(array_filter($requests, static fn($r) => ($r['to'] ?? '') === $uuid && ($r['status'] ?? '') === 'pending'));
        $sent = array_values(array_filter($requests, static fn($r) => ($r['from'] ?? '') === $uuid && ($r['status'] ?? '') === 'pending'));
        jout([
            'ok' => true, 'token' => $plainToken, 'injectorUrl' => CLR_INJECTOR,
            'profile' => public_user($u, $myFriends, $incoming),
            'friends' => array_values(array_map(static fn($fid) => isset($users[$fid]) ? public_user($users[$fid]) : null, $myFriends)),
            'requests' => $incoming, 'sent' => $sent,
        ]);
    }

    if ($action === 'logout') {
        unset($tokens[token_hash($plainToken)]);
        db_write('tokens', $tokens);
        jout(['ok' => true]);
    }

    if ($action === 'heartbeat' || $action === 'ping') {
        $users[$uuid]['lastSeen'] = time();
        $users[$uuid]['playing'] = !empty($b['playing']);
        $users[$uuid]['server'] = clean_nick((string)($b['server'] ?? ''));
        $users[$uuid]['version'] = clean_nick((string)($b['version'] ?? ''));
        db_write('users', $users);
        $incoming = count(array_filter($requests, static fn($r) => ($r['to'] ?? '') === $uuid && ($r['status'] ?? '') === 'pending'));
        jout(['ok' => true, 'pendingCount' => $incoming]);
    }

    if ($action === 'set_skin') {
        $model = ($b['skinModel'] ?? 'classic') === 'slim' ? 'slim' : 'classic';
        $raw = (string)($b['pngBase64'] ?? '');
        if ($raw === '') {
            // Reset to default skin
            $users[$uuid]['skinVersion'] = 0;
            @unlink(CLR_MEDIA . '/' . $uuid . '.png');
            $users[$uuid]['skinModel'] = $model;
            db_write('users', $users);
            jout(['ok' => true, 'profile' => public_user($u, $friends[$uuid] ?? [], [])]);
        }
        $png = base64_decode($raw, true);
        if ($png === false || strlen($png) > 524288) fail('Скин должен быть PNG до 512 КБ.');
        $dim = png_dimensions($png);
        if (!$dim || !in_array($dim, [[64, 32], [64, 64], [128, 64], [128, 128]], true)) {
            fail('Нужен PNG-скин 64×64, 64×32, 128×64 или 128×128.');
        }
        if (@file_put_contents(CLR_MEDIA . '/' . $uuid . '.png', $png, LOCK_EX) === false) fail('Не удалось сохранить скин', 500);
        $users[$uuid]['skinVersion'] = time();
        $users[$uuid]['skinModel'] = $model;
        db_write('users', $users);
        jout(['ok' => true, 'profile' => public_user($users[$uuid], $friends[$uuid] ?? [], [])]);
    }

    if ($action === 'find' || $action === 'search_users') {
        $q = mb_strtolower(clean_nick(str_field($b, 'query', 32)));
        $out = [];
        foreach ($users as $other) {
            if ($other['uuid'] === $uuid) continue;
            if ($q !== '' && !str_contains(mb_strtolower($other['username'], 'UTF-8'), $q)) continue;
            $out[] = public_user($other);
            if (count($out) >= 20) break;
        }
        jout(['ok' => true, 'users' => $out]);
    }

    if ($action === 'friend_request' || $action === 'add_friend') {
        $target = find_user_by_name($users, str_field($b, 'username', 64));
        if (!$target) fail('Игрок с таким ником CLR не найден.');
        $tid = $target['uuid'];
        if ($tid === $uuid) fail('Нельзя добавить самого себя.');
        if (in_array($tid, $friends[$uuid] ?? [], true)) fail('Этот игрок уже у вас в друзьях.');
        foreach ($requests as $r) {
            if (($r['status'] ?? '') === 'pending' && $r['type'] === 'friend' &&
                (($r['from'] === $uuid && $r['to'] === $tid) || ($r['from'] === $tid && $r['to'] === $uuid))) {
                fail('Запрос в друзья уже отправлен.');
            }
        }
        $requests[] = ['id' => bin2hex(random_bytes(8)), 'type' => 'friend', 'from' => $uuid, 'to' => $tid, 'status' => 'pending', 'created' => time()];
        db_write('requests', $requests);
        jout(['ok' => true, 'message' => 'Запрос отправлен игроку ' . $target['username'] . '.']);
    }

    if ($action === 'respond_friend') {
        $id = str_field($b, 'id', 32);
        $accept = !empty($b['accept']);
        foreach ($requests as &$r) {
            if ($r['id'] === $id && $r['type'] === 'friend' && $r['to'] === $uuid && $r['status'] === 'pending') {
                $r['status'] = $accept ? 'accepted' : 'declined';
                $from = $r['from'];
                if ($accept) {
                    $friends[$uuid] = array_values(array_unique(array_merge($friends[$uuid] ?? [], [$from])));
                    $friends[$from] = array_values(array_unique(array_merge($friends[$from] ?? [], [$uuid])));
                    db_write('friends', $friends);
                }
                db_write('requests', $requests);
                jout(['ok' => true, 'accepted' => $accept]);
            }
        }
        fail('Запрос не найден.', 404);
    }

    if ($action === 'remove_friend') {
        $fid = str_field($b, 'friendUuid', 32);
        $friends[$uuid] = array_values(array_diff($friends[$uuid] ?? [], [$fid]));
        $friends[$fid] = array_values(array_diff($friends[$fid] ?? [], [$uuid]));
        db_write('friends', $friends);
        jout(['ok' => true]);
    }

    if ($action === 'invite_friend') {
        $fid = str_field($b, 'friendUuid', 32);
        if (!in_array($fid, $friends[$uuid] ?? [], true)) fail('Приглашать можно только друзей CLR.');
        if (!isset($users[$fid])) fail('Друг не найден.');
        $server = clean_nick(str_field($b, 'server', 80));
        $version = clean_nick(str_field($b, 'version', 32));
        $requests[] = [
            'id' => bin2hex(random_bytes(8)), 'type' => 'invite', 'from' => $uuid, 'to' => $fid,
            'status' => 'pending', 'created' => time(), 'server' => $server, 'version' => $version,
        ];
        db_write('requests', $requests);
        jout(['ok' => true, 'message' => 'Приглашение отправлено: ' . $users[$fid]['username']]);
    }

    if ($action === 'respond_invite') {
        $id = str_field($b, 'id', 32);
        $accept = !empty($b['accept']);
        foreach ($requests as &$r) {
            if ($r['id'] === $id && $r['type'] === 'invite' && $r['to'] === $uuid && $r['status'] === 'pending') {
                $r['status'] = $accept ? 'accepted' : 'declined';
                $r['respondedAt'] = time();
                db_write('requests', $requests);
                jout(['ok' => true, 'accepted' => $accept, 'server' => $r['server'] ?? '', 'version' => $r['version'] ?? '']);
            }
        }
        fail('Приглашение не найдено.', 404);
    }

    if ($action === 'cancel_request') {
        $id = str_field($b, 'id', 32);
        $requests = array_values(array_filter($requests, static fn($r) => !($r['id'] === $id && ($r['from'] === $uuid || $r['to'] === $uuid))));
        db_write('requests', $requests);
        jout(['ok' => true]);
    }

    fail('Неизвестное действие: ' . $action, 404);
});
