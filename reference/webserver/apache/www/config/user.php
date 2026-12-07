<?php
function localUserConfig() {
    static $config = null;
    if ($config !== null) return $config;
    $config = array(
        'id' => '1',
        'username' => 'Roblox',
        'displayName' => 'Roblox',
        'hasVerifiedBadge' => false
    );
    $path = __DIR__ . '/user.json';
    if (is_file($path)) {
        $decoded = json_decode(file_get_contents($path), true);
        if (is_array($decoded)) $config = array_merge($config, $decoded);
    }
    // User ids are int64 values.  This server ships 32-bit PHP, so keeping
    // them as decimal strings is required to avoid silent truncation.
    $config['id'] = preg_match('/^[0-9]+$/', (string)$config['id'])
        ? (string)$config['id'] : '1';
    $config['username'] = (string)$config['username'];
    $config['displayName'] = isset($config['displayName'])
        ? (string)$config['displayName'] : $config['username'];
    $config['hasVerifiedBadge'] = !empty($config['hasVerifiedBadge']);
    return $config;
}
?>
