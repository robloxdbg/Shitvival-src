<?php
header('Content-Type: application/json');

$configPath = __DIR__ . '/config.json';
$config = array(
    'users' => array(),
    'groups' => array(),
    'defaultGroups' => array()
);

if (is_file($configPath)) {
    $configData = json_decode(file_get_contents($configPath), true);
    if (is_array($configData)) {
        if (isset($configData['users']) && is_array($configData['users'])) {
            $config['users'] = $configData['users'];
        }
        if (isset($configData['groups']) && is_array($configData['groups'])) {
            $config['groups'] = $configData['groups'];
        }
        if (isset($configData['defaultGroups']) && is_array($configData['defaultGroups'])) {
            $config['defaultGroups'] = $configData['defaultGroups'];
        }
    }
}

$requestPath = parse_url(
    isset($_SERVER['REQUEST_URI']) ? $_SERVER['REQUEST_URI'] : '/',
    PHP_URL_PATH
);
$requestPath = is_string($requestPath) ? $requestPath : '/';

$queryString = isset($_SERVER['QUERY_STRING']) && $_SERVER['QUERY_STRING'] !== ''
    ? '?' . $_SERVER['QUERY_STRING']
    : '';

function fetchRobloxGroupsApi($pathAndQuery) {
    $url = 'https://groups.roblox.com' . $pathAndQuery;
    $curl = curl_init($url);
    curl_setopt_array($curl, array(
        CURLOPT_RETURNTRANSFER => true,
        CURLOPT_FOLLOWLOCATION => true,
        CURLOPT_CONNECTTIMEOUT => 8,
        CURLOPT_TIMEOUT => 20,
        CURLOPT_SSL_VERIFYHOST => 0,
        CURLOPT_SSL_VERIFYPEER => false,
        CURLOPT_HTTPHEADER => array('Accept: application/json'),
        CURLOPT_USERAGENT => 'Roblox/WinInetRobloxApp',
    ));
    $responseBody = curl_exec($curl);
    $responseCode = (int)curl_getinfo($curl, CURLINFO_HTTP_CODE);
    curl_close($curl);

    return array(
        'code' => $responseCode,
        'body' => $responseBody
    );
}

function mergeDefaultGroups($groupsList, $defaultGroups) {
    if (!is_array($defaultGroups) || empty($defaultGroups)) {
        return $groupsList;
    }

    $existingGroupIds = array();
    foreach ($groupsList as $item) {
        if (is_array($item) && isset($item['group']['id'])) {
            $existingGroupIds[(string)$item['group']['id']] = true;
        }
    }

    $merged = array();
    foreach ($defaultGroups as $defaultItem) {
        if (is_array($defaultItem) && isset($defaultItem['group']['id'])) {
            $merged[] = $defaultItem;
            $existingGroupIds[(string)$defaultItem['group']['id']] = true;
        }
    }

    foreach ($groupsList as $item) {
        $merged[] = $item;
    }

    return $merged;
}

// User groups & roles endpoint (both v2 and v1)
// Example: /v2/users/139397628/groups/roles
// Used by Roblox client and Studio when a player loads into an experience.
if (preg_match('#^/(v1|v2)/users/(-?[0-9]+)/groups/roles/?$#i', $requestPath, $matches)) {
    $version = strtolower($matches[1]);
    $userId = $matches[2];

    // 1. Check local config overrides for this specific user
    if (isset($config['users'][(string)$userId])) {
        $userData = $config['users'][(string)$userId];
        if (is_array($userData)) {
            http_response_code(200);
            header('Cache-Control: no-cache');
            if (isset($userData['data']) && is_array($userData['data'])) {
                die(json_encode($userData));
            } else {
                die(json_encode(array('data' => $userData)));
            }
        }
    }

    // 2. Negative or 0 user IDs (e.g. Studio local player -1 or 0)
    // Return default dummy groups so studio playtests have group rank privileges
    if ((int)$userId <= 0) {
        http_response_code(200);
        header('Cache-Control: public, max-age=86400');
        die(json_encode(array('data' => $config['defaultGroups'])));
    }

    // 3. Check disk cache
    $cacheDir = __DIR__ . '/cache/users';
    $cachePath = $cacheDir . '/' . $userId . '_' . $version . '_roles.json';
    if (is_file($cachePath) && filesize($cachePath) > 0) {
        $cachedBody = file_get_contents($cachePath);
        $cachedData = json_decode($cachedBody, true);
        if (is_array($cachedData) && isset($cachedData['data'])) {
            $resultData = mergeDefaultGroups($cachedData['data'], $config['defaultGroups']);
            http_response_code(200);
            header('Cache-Control: public, max-age=86400');
            die(json_encode(array('data' => $resultData)));
        }
    }

    // 4. Upstream query to Roblox real API
    $upstream = fetchRobloxGroupsApi($requestPath . $queryString);
    if ($upstream['code'] >= 200 && $upstream['code'] < 300 && is_string($upstream['body'])) {
        $decoded = json_decode($upstream['body'], true);
        if (is_array($decoded) && isset($decoded['data'])) {
            if (!is_dir($cacheDir)) {
                mkdir($cacheDir, 0755, true);
            }
            file_put_contents($cachePath, $upstream['body'], LOCK_EX);

            $resultData = mergeDefaultGroups($decoded['data'], $config['defaultGroups']);
            http_response_code(200);
            header('Cache-Control: public, max-age=86400');
            die(json_encode(array('data' => $resultData)));
        }
    }

    // If upstream returns 400 or 404 (user doesn't exist on Roblox) or offline,
    // fallback gracefully to default dummy groups
    http_response_code(200);
    header('Cache-Control: public, max-age=86400');
    die(json_encode(array('data' => $config['defaultGroups'])));
}

// Group details endpoint
// Example: /v1/groups/1 or /v1/groups/295182
if (preg_match('#^/v1/groups/([0-9]+)/?$#i', $requestPath, $matches)) {
    $groupId = $matches[1];

    if (isset($config['groups'][(string)$groupId]) && is_array($config['groups'][(string)$groupId])) {
        $groupData = $config['groups'][(string)$groupId];
        // Omit internal 'roles' array from the main group info response if present
        $cleanGroup = $groupData;
        unset($cleanGroup['roles']);
        http_response_code(200);
        die(json_encode($cleanGroup));
    }

    $cacheDir = __DIR__ . '/cache/groups';
    $cachePath = $cacheDir . '/' . $groupId . '.json';
    if (is_file($cachePath) && filesize($cachePath) > 0) {
        $cachedBody = file_get_contents($cachePath);
        $cachedData = json_decode($cachedBody, true);
        if (is_array($cachedData) && isset($cachedData['id'])) {
            http_response_code(200);
            header('Cache-Control: public, max-age=86400');
            die($cachedBody);
        }
    }

    $upstream = fetchRobloxGroupsApi($requestPath . $queryString);
    if ($upstream['code'] >= 200 && $upstream['code'] < 300 && is_string($upstream['body'])) {
        $decoded = json_decode($upstream['body'], true);
        if (is_array($decoded) && isset($decoded['id'])) {
            if (!is_dir($cacheDir)) {
                mkdir($cacheDir, 0755, true);
            }
            file_put_contents($cachePath, $upstream['body'], LOCK_EX);
            http_response_code(200);
            header('Cache-Control: public, max-age=86400');
            die($upstream['body']);
        }
    }

    if ($upstream['code'] >= 400 && $upstream['code'] < 600 && is_string($upstream['body']) && trim($upstream['body']) !== '') {
        http_response_code($upstream['code']);
        die($upstream['body']);
    }

    http_response_code(404);
    die(json_encode(array('errors' => array(array(
        'code' => 1,
        'message' => 'Group not found'
    )))));
}

// Group roles endpoint
// Example: /v1/groups/1/roles or /v1/groups/295182/roles
if (preg_match('#^/v1/groups/([0-9]+)/roles/?$#i', $requestPath, $matches)) {
    $groupId = $matches[1];

    if (isset($config['groups'][(string)$groupId]['roles']) && is_array($config['groups'][(string)$groupId]['roles'])) {
        http_response_code(200);
        die(json_encode(array(
            'groupId' => (int)$groupId,
            'roles' => $config['groups'][(string)$groupId]['roles']
        )));
    }

    $cacheDir = __DIR__ . '/cache/groups';
    $cachePath = $cacheDir . '/' . $groupId . '_roles.json';
    if (is_file($cachePath) && filesize($cachePath) > 0) {
        $cachedBody = file_get_contents($cachePath);
        $cachedData = json_decode($cachedBody, true);
        if (is_array($cachedData) && isset($cachedData['roles'])) {
            http_response_code(200);
            header('Cache-Control: public, max-age=86400');
            die($cachedBody);
        }
    }

    $upstream = fetchRobloxGroupsApi($requestPath . $queryString);
    if ($upstream['code'] >= 200 && $upstream['code'] < 300 && is_string($upstream['body'])) {
        $decoded = json_decode($upstream['body'], true);
        if (is_array($decoded) && isset($decoded['roles'])) {
            if (!is_dir($cacheDir)) {
                mkdir($cacheDir, 0755, true);
            }
            file_put_contents($cachePath, $upstream['body'], LOCK_EX);
            http_response_code(200);
            header('Cache-Control: public, max-age=86400');
            die($upstream['body']);
        }
    }

    if ($upstream['code'] >= 400 && $upstream['code'] < 600 && is_string($upstream['body']) && trim($upstream['body']) !== '') {
        http_response_code($upstream['code']);
        die($upstream['body']);
    }

    http_response_code(200);
    die('{"groupId":' . $groupId . ',"roles":[]}');
}

// Generic cache & proxy fallback for any other groups.roblox.com endpoint
$cacheKey = md5($requestPath . $queryString);
$cacheDir = __DIR__ . '/cache/misc';
$cachePath = $cacheDir . '/' . $cacheKey . '.json';

if (is_file($cachePath) && filesize($cachePath) > 0) {
    http_response_code(200);
    header('Cache-Control: public, max-age=86400');
    die(file_get_contents($cachePath));
}

$upstream = fetchRobloxGroupsApi($requestPath . $queryString);
if ($upstream['code'] >= 200 && $upstream['code'] < 300 && is_string($upstream['body']) && trim($upstream['body']) !== '') {
    if (!is_dir($cacheDir)) {
        mkdir($cacheDir, 0755, true);
    }
    file_put_contents($cachePath, $upstream['body'], LOCK_EX);
    http_response_code(200);
    header('Cache-Control: public, max-age=86400');
    die($upstream['body']);
}

if ($upstream['code'] >= 400 && $upstream['code'] < 600 && is_string($upstream['body']) && trim($upstream['body']) !== '') {
    http_response_code($upstream['code']);
    die($upstream['body']);
}

http_response_code(200);
die(json_encode(array('data' => $config['defaultGroups'])));
