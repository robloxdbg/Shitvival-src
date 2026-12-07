<?php
// Local join identity bridge. Never persist raw authentication cookies.
function marketplaceSessionKey() {
    foreach (array('_ROBLOSECURITY', '.ROBLOSECURITY') as $name) {
        if (isset($_COOKIE[$name]) && is_string($_COOKIE[$name]) && $_COOKIE[$name] !== '') {
            return hash('sha256', $_COOKIE[$name]);
        }
    }
    // The local 0.735 client does not send auth cookies on the purchase
    // request. Join and purchase still come from the same local client, so
    // retain the dynamic player identity by connection when no auth cookie
    // is available. This avoids inventing or hardcoding a player id.
    $remoteAddress = isset($_SERVER['REMOTE_ADDR']) ? trim((string)$_SERVER['REMOTE_ADDR']) : '';
    return $remoteAddress !== '' ? 'remote:' . $remoteAddress : '';
}

function marketplaceJoinSession($identity = null) {
    $key = marketplaceSessionKey();
    if ($key === '') return null;
    // Outside the HTTP document roots.
    $path = dirname(__FILE__) . '/../../logs/marketplace-sessions.json';
    $handle = @fopen($path, 'c+');
    if (!$handle) return null;
    if (!flock($handle, LOCK_EX)) { fclose($handle); return null; }
    $sessions = json_decode(stream_get_contents($handle), true);
    if (!is_array($sessions)) $sessions = array();
    if (is_array($identity)) {
        $identity['expiresAt'] = time() + 86400;
        $sessions[$key] = $identity;
        foreach ($sessions as $sessionKey => $entry) {
            if (!isset($entry['expiresAt']) || $entry['expiresAt'] < time()) unset($sessions[$sessionKey]);
        }
        $encoded = json_encode($sessions);
        rewind($handle);
        ftruncate($handle, 0);
        fwrite($handle, $encoded);
        fflush($handle);
    }
    $result = isset($sessions[$key]) && isset($sessions[$key]['expiresAt'])
        && $sessions[$key]['expiresAt'] >= time() ? $sessions[$key] : null;
    flock($handle, LOCK_UN);
    fclose($handle);
    return $result;
}
