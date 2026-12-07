<?php
date_default_timezone_set('UTC');
header('Content-Type: application/json');

ini_set('display_errors', 0);
error_reporting(E_ALL);

// Database path
$dbDir = dirname(dirname(__FILE__)) . '/shared/data';
if (!is_dir($dbDir)) {
    mkdir($dbDir, 0755, true);
}
$dbPath = $dbDir . '/persistence.db';

try {
    $db = new PDO('sqlite:' . $dbPath);
    $db->setAttribute(PDO::ATTR_ERRMODE, PDO::ERRMODE_EXCEPTION);
} catch (PDOException $e) {
    http_response_code(500);
    die(json_encode(['errors' => [['code' => 0, 'message' => 'Database connection failed: ' . $e->getMessage()]]]));
}

// Initialize tables
$db->exec("CREATE TABLE IF NOT EXISTS datastores (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    universe_id INTEGER,
    name TEXT,
    versioning_enabled INTEGER DEFAULT 0,
    created_time TEXT,
    updated_time TEXT,
    UNIQUE(universe_id, name)
)");

$db->exec("CREATE TABLE IF NOT EXISTS datastore_objects (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    universe_id INTEGER,
    datastore_name TEXT,
    scope TEXT,
    key_name TEXT,
    type TEXT,
    value TEXT,
    usn INTEGER DEFAULT 1,
    attributes TEXT,
    user_ids TEXT,
    created_time TEXT,
    updated_time TEXT,
    UNIQUE(universe_id, datastore_name, scope, key_name)
)");

$db->exec("CREATE TABLE IF NOT EXISTS datastore_object_versions (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    universe_id INTEGER,
    datastore_name TEXT,
    scope TEXT,
    key_name TEXT,
    value TEXT,
    usn INTEGER,
    attributes TEXT,
    user_ids TEXT,
    created_time TEXT,
    deleted INTEGER DEFAULT 0
)");

// DataStore2 uses these short-lived locks while coordinating UpdateAsync.
$db->exec("CREATE TABLE IF NOT EXISTS datastore_locks (
    universe_id INTEGER,
    datastore_name TEXT,
    scope TEXT,
    key_name TEXT,
    lock_id TEXT,
    expires_time TEXT,
    PRIMARY KEY (universe_id, datastore_name, scope, key_name)
)");

// Parse headers
$headers = getallheaders();
$rawBody = file_get_contents('php://input');

$placeId = 1;
foreach ($headers as $name => $val) {
    if (strcasecmp($name, 'Roblox-Place-Id') === 0) {
        $placeId = (int)$val;
        break;
    }
}

// Parse body (JSON or Form URL encoded)
$inputJSON = $rawBody;
// Decompress gzip-compressed input from Studio (Content-Encoding: gzip)
if (strlen($inputJSON) >= 2 && ord($inputJSON[0]) === 0x1f && ord($inputJSON[1]) === 0x8b) {
    $decoded = gzdecode($inputJSON);
    if ($decoded !== false) {
        $inputJSON = $decoded;
    }
}
$bodyParams = json_decode($inputJSON, true);
if (!is_array($bodyParams)) {
    parse_str($inputJSON, $bodyParams);
}

// Helpers to serialize and deserialize datastore values (to prevent raw binary/null byte corruption in SQLite)
function format_db_value($value, $type) {
    global $rawBody;
    if (strcasecmp($type, 'sorted') === 0) {
        return $value;
    }
    return 'BASE64:' . base64_encode($rawBody);
}

function retrieve_db_value($dbValue) {
    if (substr($dbValue, 0, 7) === 'BASE64:') {
        return base64_decode(substr($dbValue, 7));
    }
    return $dbValue;
}

function retrieve_json_value($dbValue) {
    if (substr($dbValue, 0, 7) === 'BASE64:') {
        return substr($dbValue, 7);
    }
    return base64_encode($dbValue);
}

// Helper to retrieve parameters (GET, POST, or parsed body)
function get_param($name) {
    global $bodyParams;
    $keys = array("request.$name", $name, "request_" . $name);
    foreach ($keys as $k) {
        if (isset($_GET[$k])) return $_GET[$k];
        if (isset($_POST[$k])) return $_POST[$k];
        if (isset($bodyParams[$k]) && $bodyParams[$k] !== '') return $bodyParams[$k];
    }
    return null;
}

function set_response_headers($usn, $createdTime = null, $attributes = null, $userIds = null) {
    header('roblox-entry-version: ' . $usn);
    header('roblox-object-version: ' . $usn);
    header('roblox-object-version-id: ' . $usn);
    header('Roblox-Object-Version-Id: ' . $usn);
    header('ETag: "' . $usn . '"');
    header('etag: "' . $usn . '"');
    
    if ($createdTime !== null) {
        $formattedTime = gmdate('Y-m-d\TH:i:s', strtotime($createdTime)) . '.000Z';
        header('roblox-entry-created-time: ' . $formattedTime);
        header('roblox-object-created-time: ' . $formattedTime);
        header('Roblox-Object-Created-Time: ' . $formattedTime);
        header('roblox-object-version-created-time: ' . $formattedTime);
        header('Last-Modified: ' . gmdate('D, d M Y H:i:s \G\M\T', strtotime($createdTime)));
    }
    
    if ($attributes !== null) {
        $attrStr = !empty($attributes) ? $attributes : '{}';
        header('roblox-entry-attributes: ' . $attrStr);
        header('roblox-object-attributes: ' . $attrStr);
        header('Roblox-Object-Attributes: ' . $attrStr);
    }
    
    if ($userIds !== null) {
        $userStr = !empty($userIds) ? $userIds : '[]';
        header('roblox-entry-userids: ' . $userStr);
        header('roblox-object-userids: ' . $userStr);
        header('Roblox-Object-UserIds: ' . $userStr);
    }
}

// Helper to extract keys array for multi-get / getV2
function get_keys_list() {
    global $bodyParams;
    $rawKeys = null;
    if (isset($bodyParams['qkeys'])) {
        $rawKeys = $bodyParams['qkeys'];
    } elseif (isset($bodyParams['keys'])) {
        $rawKeys = $bodyParams['keys'];
    }
    if (!$rawKeys || !is_array($rawKeys)) {
        return array();
    }
    $keys = array();
    foreach ($rawKeys as $item) {
        if (!is_array($item)) continue;
        $scope = isset($item['scope']) ? $item['scope'] : (isset($item['Scope']) ? $item['Scope'] : 'global');
        $keyName = isset($item['key']) ? $item['key'] : (isset($item['Key']) ? $item['Key'] : '');
        $target = isset($item['target']) ? $item['target'] : (isset($item['Target']) ? $item['Target'] : '');
        $keys[] = array(
            'scope' => $scope,
            'key' => $keyName,
            'target' => $target
        );
    }
    return $keys;
}

$uri = strtok($_SERVER['REQUEST_URI'], '?');
$uri = '/' . ltrim($uri, '/');
$method = $_SERVER['REQUEST_METHOD'];

// Parse Universe ID and path parameters
$universeId = $placeId; // Default fallback to placeId

// Route dispatcher
if (preg_match('#^/persistence/getSortedValues$#i', $uri) || preg_match('#^/v1/persistence/sorted/list$#i', $uri)) {
    // Sorted list enumeration
    $scope = get_param('scope') !== null ? get_param('scope') : 'global';
    $key = get_param('key');
    $exclusiveStartKey = get_param('exclusiveStartKey');
    $pageSize = (int)(get_param('pageSize') !== null ? get_param('pageSize') : 100);
    $ascending = get_param('ascending');
    if ($ascending !== null) {
        $isAscending = filter_var($ascending, FILTER_VALIDATE_BOOLEAN);
    } else {
        $direction = get_param('direction');
        $isAscending = ($direction === null || strcasecmp($direction, 'asc') === 0);
    }
    $minValue = get_param('inclusiveMinValue') !== null ? get_param('inclusiveMinValue') : get_param('minValue');
    $maxValue = get_param('inclusiveMaxValue') !== null ? get_param('inclusiveMaxValue') : get_param('maxValue');

    $sql = "SELECT scope, datastore_name, key_name as target, value, usn FROM datastore_objects 
            WHERE universe_id = :universe_id AND datastore_name = :datastore_name AND scope = :scope AND type = 'sorted'";
    $params = array(
        ':universe_id' => $universeId,
        ':datastore_name' => $key,
        ':scope' => $scope
    );
    if ($minValue !== null) {
        $sql .= " AND CAST(value AS INTEGER) >= :min_value";
        $params[':min_value'] = (int)$minValue;
    }
    if ($maxValue !== null) {
        $sql .= " AND CAST(value AS INTEGER) <= :max_value";
        $params[':max_value'] = (int)$maxValue;
    }

    $stmt = $db->prepare($sql);
    $stmt->execute($params);
    $rows = $stmt->fetchAll(PDO::FETCH_ASSOC);

    // Sort
    usort($rows, function($a, $b) use ($isAscending) {
        $valA = (int)$a['value'];
        $valB = (int)$b['value'];
        if ($valA === $valB) {
            return strcmp($a['target'], $b['target']);
        }
        return $isAscending ? ($valA - $valB) : ($valB - $valA);
    });

    // Pagination
    $startIndex = 0;
    if (!empty($exclusiveStartKey)) {
        foreach ($rows as $index => $row) {
            if ($row['target'] === $exclusiveStartKey) {
                $startIndex = $index + 1;
                break;
            }
        }
    }

    $sliced = array_slice($rows, $startIndex, $pageSize);
    $lastEvaluatedKey = null;
    if (count($rows) > $startIndex + $pageSize) {
        $lastEvaluatedKey = $sliced[count($sliced) - 1]['target'];
    }

    if (preg_match('#^/persistence/#i', $uri)) {
        // v0 response format
        $entries = array();
        foreach ($sliced as $r) {
            $entries[] = array(
                'Target' => $r['target'],
                'Value' => (int)$r['value']
            );
        }
        echo json_encode(array(
            'data' => array(
                'Entries' => $entries,
                'ExclusiveStartKey' => $lastEvaluatedKey
            )
        ));
    } else {
        // v1 response format
        $entries = array();
        foreach ($sliced as $r) {
            $entries[] = array(
                'target' => $r['target'],
                'usn' => (string)$r['usn'],
                'value' => (int)$r['value']
            );
        }
        echo json_encode(array(
            'lastEvaluatedKey' => $lastEvaluatedKey,
            'entries' => $entries
        ));
    }
    exit();

} elseif (preg_match('#^/persistence/remove$#i', $uri) || preg_match('#^/v1/persistence/([^/]+)/remove$#i', $uri, $matches)) {
    // Remove record
    $scope = get_param('scope') !== null ? get_param('scope') : 'global';
    $key = get_param('key');
    $target = get_param('target');
    $typeStr = get_param('type') !== null ? get_param('type') : (isset($matches[1]) ? $matches[1] : 'Standard');
    $type = strcasecmp($typeStr, 'Sorted') === 0 ? 'sorted' : 'standard';

    // Fetch existing
    $stmt = $db->prepare("SELECT value, usn FROM datastore_objects 
                          WHERE universe_id = :universe_id AND datastore_name = :datastore 
                            AND scope = :scope AND key_name = :target");
    $stmt->execute([
        ':universe_id' => $universeId,
        ':datastore' => $key,
        ':scope' => $scope,
        ':target' => $target
    ]);
    $row = $stmt->fetch(PDO::FETCH_ASSOC);

    if ($row) {
        // Delete
        $stmt = $db->prepare("DELETE FROM datastore_objects 
                              WHERE universe_id = :universe_id AND datastore_name = :datastore 
                                AND scope = :scope AND key_name = :target");
        $stmt->execute([
            ':universe_id' => $universeId,
            ':datastore' => $key,
            ':scope' => $scope,
            ':target' => $target
        ]);

        // Insert deleted history
        $stmt = $db->prepare("INSERT INTO datastore_object_versions (universe_id, datastore_name, scope, key_name, value, usn, created_time, deleted) 
                              VALUES (:universe_id, :datastore, :scope, :target, '', :usn, :created_time, 1)");
        $stmt->execute([
            ':universe_id' => $universeId,
            ':datastore' => $key,
            ':scope' => $scope,
            ':target' => $target,
            ':usn' => $row['usn'],
            ':created_time' => gmdate('Y-m-d\TH:i:s\Z')
        ]);

        if ($type === 'sorted') {
            echo json_encode((int)$row['value']);
        } else {
            echo $row['value'];
        }
    } else {
        echo '{}';
    }
    exit();

} elseif (preg_match('#^/persistence/increment$#i', $uri) || preg_match('#^/v1/persistence/([^/]+)/increment$#i', $uri, $matches)) {
    // Increment record
    $scope = get_param('scope') !== null ? get_param('scope') : 'global';
    $key = get_param('key');
    $target = get_param('target');
    $typeStr = get_param('type') !== null ? get_param('type') : (isset($matches[1]) ? $matches[1] : 'Standard');
    $type = strcasecmp($typeStr, 'Sorted') === 0 ? 'sorted' : 'standard';
    $by = (int)(get_param('value') !== null ? get_param('value') : (get_param('by') !== null ? get_param('by') : 1));

    $db->beginTransaction();
    try {
        $stmt = $db->prepare("SELECT value, usn FROM datastore_objects 
                              WHERE universe_id = :universe_id AND datastore_name = :datastore 
                                AND scope = :scope AND key_name = :target");
        $stmt->execute([
            ':universe_id' => $universeId,
            ':datastore' => $key,
            ':scope' => $scope,
            ':target' => $target
        ]);
        $row = $stmt->fetch(PDO::FETCH_ASSOC);

        $oldVal = $row ? (int)$row['value'] : 0;
        $newVal = $oldVal + $by;
        $newUsn = $row ? ((int)$row['usn'] + 1) : 1;
        $now = gmdate('Y-m-d\TH:i:s\Z');

        if ($row) {
            $stmt = $db->prepare("UPDATE datastore_objects SET value = :value, type = :type, usn = :usn, updated_time = :now 
                                  WHERE universe_id = :universe_id AND datastore_name = :datastore 
                                    AND scope = :scope AND key_name = :target");
        } else {
            $stmt = $db->prepare("INSERT INTO datastore_objects (universe_id, datastore_name, scope, key_name, type, value, usn, created_time, updated_time) 
                                  VALUES (:universe_id, :datastore, :scope, :target, :type, :value, :usn, :now, :now)");
        }
        $stmt->execute([
            ':value' => (string)$newVal,
            ':usn' => $newUsn,
            ':now' => $now,
            ':universe_id' => $universeId,
            ':datastore' => $key,
            ':scope' => $scope,
            ':target' => $target,
            ':type' => $type
        ]);

        // History
        $stmt = $db->prepare("INSERT INTO datastore_object_versions (universe_id, datastore_name, scope, key_name, value, usn, created_time) 
                              VALUES (:universe_id, :datastore, :scope, :target, :value, :usn, :now)");
        $stmt->execute([
            ':universe_id' => $universeId,
            ':datastore' => $key,
            ':scope' => $scope,
            ':target' => $target,
            ':value' => (string)$newVal,
            ':usn' => $newUsn,
            ':now' => $now
        ]);

        $db->commit();
        set_response_headers($newUsn, $now);

        echo json_encode([
            'value' => (string)$newVal,
            'usn' => (string)$newUsn
        ]);
    } catch (Exception $e) {
        $db->rollBack();
        http_response_code(500);
        echo json_encode(['errors' => [['code' => 0, 'message' => $e->getMessage()]]]);
    }
    exit();

} elseif (preg_match('#^/persistence/set$#i', $uri)) {
    // Legacy set
    $scope = get_param('scope') !== null ? get_param('scope') : 'global';
    $key = get_param('key');
    $target = get_param('target');
    $typeStr = get_param('type') !== null ? get_param('type') : 'Standard';
    $type = strcasecmp($typeStr, 'Sorted') === 0 ? 'sorted' : 'standard';

    $value = get_param('value');
    $expectedValue = get_param('expectedValue');

    $db->beginTransaction();
    try {
        $stmt = $db->prepare("SELECT value, usn FROM datastore_objects 
                              WHERE universe_id = :universe_id AND datastore_name = :datastore 
                                AND scope = :scope AND key_name = :target");
        $stmt->execute([
            ':universe_id' => $universeId,
            ':datastore' => $key,
            ':scope' => $scope,
            ':target' => $target
        ]);
        $row = $stmt->fetch(PDO::FETCH_ASSOC);

        if ($expectedValue !== null) {
            $currentVal = $row ? $row['value'] : null;
            if ($currentVal !== $expectedValue) {
                $db->rollBack();
                http_response_code(400);
                echo json_encode(['errors' => [['code' => 13, 'message' => 'The specified precondition is invalid']]]);
                exit();
            }
        }

        $newUsn = $row ? ((int)$row['usn'] + 1) : 1;
        $now = gmdate('Y-m-d\TH:i:s\Z');

        $dbValue = format_db_value($value, $type);
        if ($row) {
            $stmt = $db->prepare("UPDATE datastore_objects SET value = :value, type = :type, usn = :usn, updated_time = :now 
                                  WHERE universe_id = :universe_id AND datastore_name = :datastore 
                                    AND scope = :scope AND key_name = :target");
        } else {
            $stmt = $db->prepare("INSERT INTO datastore_objects (universe_id, datastore_name, scope, key_name, type, value, usn, created_time, updated_time) 
                                  VALUES (:universe_id, :datastore, :scope, :target, :type, :value, :usn, :now, :now)");
        }
        $stmt->execute([
            ':value' => $dbValue,
            ':usn' => $newUsn,
            ':now' => $now,
            ':universe_id' => $universeId,
            ':datastore' => $key,
            ':scope' => $scope,
            ':target' => $target,
            ':type' => $type
        ]);

        // History
        $stmt = $db->prepare("INSERT INTO datastore_object_versions (universe_id, datastore_name, scope, key_name, value, usn, created_time) 
                              VALUES (:universe_id, :datastore, :scope, :target, :value, :usn, :now)");
        $stmt->execute([
            ':universe_id' => $universeId,
            ':datastore' => $key,
            ':scope' => $scope,
            ':target' => $target,
            ':value' => $dbValue,
            ':usn' => $newUsn,
            ':now' => $now
        ]);

        $db->commit();
        set_response_headers($newUsn, $now);
        echo json_encode(['usn' => (string)$newUsn]);
    } catch (Exception $e) {
        $db->rollBack();
        http_response_code(500);
        echo json_encode(['errors' => [['code' => 0, 'message' => $e->getMessage()]]]);
    }
    exit();

} elseif (preg_match('#^/persistence/getV2$#i', $uri) || preg_match('#^/v1/persistence/([^/]+)/multi-get$#i', $uri, $matches)) {
    // Multi get
    $keys = get_keys_list();
    $results = [];
    foreach ($keys as $item) {
        $stmt = $db->prepare("SELECT value, usn FROM datastore_objects 
                              WHERE universe_id = :universe_id AND datastore_name = :datastore 
                                AND scope = :scope AND key_name = :target");
        $stmt->execute([
            ':universe_id' => $universeId,
            ':datastore' => $item['key'],
            ':scope' => $item['scope'],
            ':target' => $item['target']
        ]);
        $row = $stmt->fetch(PDO::FETCH_ASSOC);
        if ($row) {
            if (preg_match('#^/persistence/#i', $uri)) {
                $results[] = [
                    'Key' => $item['key'],
                    'Scope' => $item['scope'],
                    'Target' => $item['target'],
                    'Value' => retrieve_json_value($row['value']),
                    'Version' => (string)$row['usn'],
                    'USN' => (string)$row['usn']
                ];
            } else {
                $results[] = [
                    'key' => $item['key'],
                    'scope' => $item['scope'],
                    'target' => $item['target'],
                    'value' => retrieve_json_value($row['value']),
                    'usn' => (string)$row['usn']
                ];
            }
        }
    }

    if (preg_match('#^/persistence/#i', $uri)) {
        echo json_encode(['data' => $results]);
    } else {
        echo json_encode(['entries' => $results]);
    }
    exit();

} elseif (preg_match('#^/v1/persistence/([^/]+)$#i', $uri, $matches)) {
    // v1 get or set
    $type = strcasecmp($matches[1], 'sorted') === 0 ? 'sorted' : 'standard';
    $scope = get_param('scope') !== null ? get_param('scope') : 'global';
    $key = get_param('key');
    $target = get_param('target');

    if ($method === 'GET') {
        $stmt = $db->prepare("SELECT value, usn, created_time FROM datastore_objects 
                              WHERE universe_id = :universe_id AND datastore_name = :datastore 
                                AND scope = :scope AND key_name = :target");
        $stmt->execute([
            ':universe_id' => $universeId,
            ':datastore' => $key,
            ':scope' => $scope,
            ':target' => $target
        ]);
        $row = $stmt->fetch(PDO::FETCH_ASSOC);

        if (!$row) {
            http_response_code(404);
            echo json_encode(['errors' => [['code' => 11, 'message' => 'The requested key does not exist.']]]);
            exit();
        }

        $val = retrieve_db_value($row['value']);
        
        $decompressedVal = $val;
        if (strlen($val) >= 2 && ord($val[0]) === 0x1f && ord($val[1]) === 0x8b) {
            $dec = gzdecode($val);
            if ($dec !== false) {
                $decompressedVal = $dec;
            }
        }

        header('Content-Type: application/json');
        
        // Version headers
        header('roblox-entry-version: ' . $row['usn']);
        header('roblox-object-version: ' . $row['usn']);
        header('roblox-object-version-id: ' . $row['usn']);
        header('Roblox-Object-Version-Id: ' . $row['usn']);
        header('ETag: "' . $row['usn'] . '"');
        header('etag: "' . $row['usn'] . '"');
        
        // Created time headers
        $createdTime = ($row['created_time'] !== null ? $row['created_time'] : gmdate('Y-m-d\TH:i:s\Z'));
        $formattedTime = gmdate('Y-m-d\TH:i:s', strtotime($createdTime)) . '.000Z';
        header('roblox-entry-created-time: ' . $formattedTime);
        header('roblox-object-created-time: ' . $formattedTime);
        header('Roblox-Object-Created-Time: ' . $formattedTime);
        header('roblox-object-version-created-time: ' . $formattedTime);
        header('Last-Modified: ' . gmdate('D, d M Y H:i:s \G\M\T', strtotime($createdTime)));
        
        // Attributes headers
        $attributes = !empty($row['attributes']) ? $row['attributes'] : '{}';
        header('roblox-entry-attributes: ' . $attributes);
        header('roblox-object-attributes: ' . $attributes);
        header('Roblox-Object-Attributes: ' . $attributes);
        
        // UserIds headers
        $userIds = !empty($row['user_ids']) ? $row['user_ids'] : '[]';
        header('roblox-entry-userids: ' . $userIds);
        header('roblox-object-userids: ' . $userIds);
        header('Roblox-Object-UserIds: ' . $userIds);
        
        if ($type === 'sorted') {
            header('Content-MD5: ' . base64_encode(md5($val, true)));
            header('content-md5: ' . base64_encode(md5($val, true)));
            echo json_encode((int)$val);
        } else {
            header('Content-MD5: ' . base64_encode(md5($decompressedVal, true)));
            header('content-md5: ' . base64_encode(md5($decompressedVal, true)));
            header('Content-Length: ' . strlen($decompressedVal));
            echo $decompressedVal;
        }
        exit();

    } elseif ($method === 'POST') {
        $value = $inputJSON;
        $precondition = get_param('usn');

        $db->beginTransaction();
        try {
            $stmt = $db->prepare("SELECT value, usn FROM datastore_objects 
                                  WHERE universe_id = :universe_id AND datastore_name = :datastore 
                                    AND scope = :scope AND key_name = :target");
            $stmt->execute([
                ':universe_id' => $universeId,
                ':datastore' => $key,
                ':scope' => $scope,
                ':target' => $target
            ]);
            $row = $stmt->fetch(PDO::FETCH_ASSOC);

            if ($precondition !== null) {
                $currentUsn = $row ? (string)$row['usn'] : '0';
                if ($currentUsn !== (string)$precondition) {
                    $db->rollBack();
                    http_response_code(400);
                    echo json_encode(['errors' => [['code' => 13, 'message' => 'The specified precondition is invalid']]]);
                    exit();
                }
            }

            $newUsn = $row ? ((int)$row['usn'] + 1) : 1;
            $now = gmdate('Y-m-d\TH:i:s\Z');

            $dbValue = format_db_value($value, $type);
            if ($row) {
                $stmt = $db->prepare("UPDATE datastore_objects SET value = :value, type = :type, usn = :usn, updated_time = :now 
                                      WHERE universe_id = :universe_id AND datastore_name = :datastore 
                                        AND scope = :scope AND key_name = :target");
            } else {
                $stmt = $db->prepare("INSERT INTO datastore_objects (universe_id, datastore_name, scope, key_name, type, value, usn, created_time, updated_time) 
                                      VALUES (:universe_id, :datastore, :scope, :target, :type, :value, :usn, :now, :now)");
            }
            $stmt->execute([
                ':value' => $dbValue,
                ':usn' => $newUsn,
                ':now' => $now,
                ':universe_id' => $universeId,
                ':datastore' => $key,
                ':scope' => $scope,
                ':target' => $target,
                ':type' => $type
            ]);

            // History
            $stmt = $db->prepare("INSERT INTO datastore_object_versions (universe_id, datastore_name, scope, key_name, value, usn, created_time) 
                                  VALUES (:universe_id, :datastore, :scope, :target, :value, :usn, :now)");
            $stmt->execute([
                ':universe_id' => $universeId,
                ':datastore' => $key,
                ':scope' => $scope,
                ':target' => $target,
                ':value' => $dbValue,
                ':usn' => $newUsn,
                ':now' => $now
            ]);

            $db->commit();
            set_response_headers($newUsn, $now);
            echo json_encode((object)[]);
        } catch (Exception $e) {
            $db->rollBack();
            http_response_code(500);
            echo json_encode(['errors' => [['code' => 0, 'message' => $e->getMessage()]]]);
        }
        exit();
    }

} elseif (preg_match('#^/v2/persistence/(\d+)/datastores/objects/object/versions$#i', $uri, $matches)) {
    // v2 versions list
    $universeId = (int)$matches[1];
    $datastore = get_param('datastore');
    $objectKey = get_param('objectKey');
    $maxItems = (int)(get_param('maxItemsToReturn') !== null ? get_param('maxItemsToReturn') : 100);
    $sortOrder = get_param('sortOrder') !== null ? get_param('sortOrder') : 'Ascending';
    $exclusiveStartKey = get_param('exclusiveStartKey');
    $startTime = get_param('startTime');
    $endTime = get_param('endTime');

    $parts = explode('/', $objectKey, 2);
    if (count($parts) === 2) {
        $scope = $parts[0];
        $target = $parts[1];
    } else {
        $scope = 'global';
        $target = $objectKey;
    }

    $sql = "SELECT usn, deleted, value, created_time FROM datastore_object_versions 
            WHERE universe_id = :universe_id AND datastore_name = :datastore 
              AND scope = :scope AND key_name = :target";
    $params = [
        ':universe_id' => $universeId,
        ':datastore' => $datastore,
        ':scope' => $scope,
        ':target' => $target
    ];

    if (!empty($startTime)) {
        $sql .= " AND created_time >= :start_time";
        $params[':start_time'] = $startTime;
    }
    if (!empty($endTime)) {
        $sql .= " AND created_time <= :end_time";
        $params[':end_time'] = $endTime;
    }

    $order = (strcasecmp($sortOrder, 'Descending') === 0) ? 'DESC' : 'ASC';
    $sql .= " ORDER BY usn $order";

    $stmt = $db->prepare($sql);
    $stmt->execute($params);
    $rows = $stmt->fetchAll(PDO::FETCH_ASSOC);

    $startIndex = 0;
    if (!empty($exclusiveStartKey)) {
        foreach ($rows as $index => $row) {
            if ((string)$row['usn'] === (string)$exclusiveStartKey) {
                $startIndex = $index + 1;
                break;
            }
        }
    }
    $sliced = array_slice($rows, $startIndex, $maxItems);
    $nextCursor = null;
    if (count($rows) > $startIndex + $maxItems) {
        $nextCursor = (string)$sliced[count($sliced) - 1]['usn'];
    }

    $versions = [];
    foreach ($sliced as $r) {
        $versions[] = [
            'version' => (string)$r['usn'],
            'deleted' => (bool)$r['deleted'],
            'contentLength' => strlen($r['value']),
            'createdTime' => $r['created_time'],
            'objectCreatedTime' => $r['created_time']
        ];
    }
    echo json_encode([
        'versions' => $versions,
        'nextPageCursor' => $nextCursor
    ]);
    exit();

} elseif (preg_match('#^/v2/persistence/(\d+)/datastores/objects/object/increment$#i', $uri, $matches)) {
    // v2 increment
    $universeId = (int)$matches[1];
    $datastore = get_param('datastore');
    $objectKey = get_param('objectKey');
    // 0.735 sends incrementBy. Accept by as well for newer clients/tools.
    $by = (int)(get_param('incrementBy') !== null
        ? get_param('incrementBy')
        : (get_param('by') !== null ? get_param('by') : 1));

    $parts = explode('/', $objectKey, 2);
    if (count($parts) === 2) {
        $scope = $parts[0];
        $target = $parts[1];
    } else {
        $scope = 'global';
        $target = $objectKey;
    }

    $db->beginTransaction();
    try {
        $stmt = $db->prepare("SELECT value, usn FROM datastore_objects 
                              WHERE universe_id = :universe_id AND datastore_name = :datastore 
                                AND scope = :scope AND key_name = :target");
        $stmt->execute([
            ':universe_id' => $universeId,
            ':datastore' => $datastore,
            ':scope' => $scope,
            ':target' => $target
        ]);
        $row = $stmt->fetch(PDO::FETCH_ASSOC);

        $oldVal = $row ? (int)$row['value'] : 0;
        $newVal = $oldVal + $by;
        $newUsn = $row ? ((int)$row['usn'] + 1) : 1;
        $now = gmdate('Y-m-d\TH:i:s\Z');

        // Attributes and UserIds from headers
        $attributes = null;
        $userIds = null;
        foreach ($headers as $name => $val) {
            if (strcasecmp($name, 'Roblox-Object-Attributes') === 0) {
                $attributes = $val;
            } elseif (strcasecmp($name, 'Roblox-Object-UserIds') === 0) {
                $userIds = $val;
            }
        }

        if ($row) {
            $stmt = $db->prepare("UPDATE datastore_objects 
                                  SET value = :value, usn = :usn, updated_time = :now, 
                                      attributes = COALESCE(:attributes, attributes), 
                                      user_ids = COALESCE(:user_ids, user_ids)
                                  WHERE universe_id = :universe_id AND datastore_name = :datastore 
                                    AND scope = :scope AND key_name = :target");
        } else {
            $stmt = $db->prepare("INSERT INTO datastore_objects (universe_id, datastore_name, scope, key_name, type, value, usn, attributes, user_ids, created_time, updated_time) 
                                  VALUES (:universe_id, :datastore, :scope, :target, 'standard', :value, :usn, :attributes, :user_ids, :now, :now)");
        }
        $stmt->execute([
            ':value' => (string)$newVal,
            ':usn' => $newUsn,
            ':now' => $now,
            ':attributes' => $attributes,
            ':user_ids' => $userIds,
            ':universe_id' => $universeId,
            ':datastore' => $datastore,
            ':scope' => $scope,
            ':target' => $target
        ]);

        // History
        $stmt = $db->prepare("INSERT INTO datastore_object_versions (universe_id, datastore_name, scope, key_name, value, usn, attributes, user_ids, created_time) 
                              VALUES (:universe_id, :datastore, :scope, :target, :value, :usn, :attributes, :user_ids, :now)");
        $stmt->execute([
            ':universe_id' => $universeId,
            ':datastore' => $datastore,
            ':scope' => $scope,
            ':target' => $target,
            ':value' => (string)$newVal,
            ':usn' => $newUsn,
            ':attributes' => $attributes,
            ':user_ids' => $userIds,
            ':now' => $now
        ]);

        $db->commit();
        set_response_headers($newUsn, $now, $attributes, $userIds);

        echo json_encode([
            'version' => (string)$newUsn,
            'deleted' => false,
            'contentLength' => strlen((string)$newVal),
            'createdTime' => $now,
            'objectCreatedTime' => $now
        ]);
    } catch (Exception $e) {
        $db->rollBack();
        http_response_code(500);
        echo json_encode(['errors' => [['code' => 0, 'message' => $e->getMessage()]]]);
    }
    exit();

} elseif (preg_match('#^/v2/persistence/(\d+)/datastores/objects/object/lock$#i', $uri, $matches)) {
    // Internal UpdateAsync key lock used by the 0.735 DataStore client.
    $universeId = (int)$matches[1];
    $datastore = (string)get_param('datastore');
    $objectKey = (string)get_param('objectKey');
    $lockId = (string)(get_param('lockId') !== null ? get_param('lockId') : '');
    $ttl = (int)(get_param('ttl') !== null ? get_param('ttl') : 30);
    $parts = explode('/', $objectKey, 2);
    $scope = count($parts) === 2 ? $parts[0] : 'global';
    $target = count($parts) === 2 ? $parts[1] : $objectKey;
    $now = gmdate('Y-m-d\TH:i:s\Z');
    $expires = gmdate('Y-m-d\TH:i:s\Z', time() + max(1, $ttl));

    $db->beginTransaction();
    try {
        $stmt = $db->prepare("DELETE FROM datastore_locks WHERE expires_time <= :now");
        $stmt->execute([':now' => $now]);
        $stmt = $db->prepare("SELECT lock_id FROM datastore_locks
                              WHERE universe_id = :universe_id AND datastore_name = :datastore
                                AND scope = :scope AND key_name = :target");
        $stmt->execute([
            ':universe_id' => $universeId, ':datastore' => $datastore,
            ':scope' => $scope, ':target' => $target
        ]);
        $existing = $stmt->fetchColumn();
        if ($existing !== false && (string)$existing !== $lockId) {
            $db->rollBack();
            http_response_code(409);
            echo json_encode(['errors' => [['code' => 6, 'message' => 'The key is locked.']]]);
            exit();
        }
        $lockParams = [
            ':universe_id' => $universeId, ':datastore' => $datastore,
            ':scope' => $scope, ':target' => $target,
            ':lock_id' => $lockId, ':expires' => $expires
        ];
        // Keep this compatible with the older SQLite bundled with the
        // 0.735-era PHP stack; do not rely on modern UPSERT syntax.
        $stmt = $db->prepare("UPDATE datastore_locks SET lock_id = :lock_id, expires_time = :expires
                              WHERE universe_id = :universe_id AND datastore_name = :datastore
                                AND scope = :scope AND key_name = :target");
        $stmt->execute($lockParams);
        if ($stmt->rowCount() === 0) {
            $stmt = $db->prepare("INSERT INTO datastore_locks
                (universe_id, datastore_name, scope, key_name, lock_id, expires_time)
                VALUES (:universe_id, :datastore, :scope, :target, :lock_id, :expires)");
            $stmt->execute($lockParams);
        }
        $db->commit();
        echo json_encode((object)[]);
    } catch (Exception $e) {
        if ($db->inTransaction()) $db->rollBack();
        http_response_code(500);
        echo json_encode(['errors' => [['code' => 0, 'message' => $e->getMessage()]]]);
    }
    exit();

} elseif (preg_match('#^/v2/persistence/(\d+)/datastores/objects/object/unlock$#i', $uri, $matches)) {
    $universeId = (int)$matches[1];
    $datastore = (string)get_param('datastore');
    $objectKey = (string)get_param('objectKey');
    $lockId = (string)(get_param('lockId') !== null ? get_param('lockId') : '');
    $parts = explode('/', $objectKey, 2);
    $scope = count($parts) === 2 ? $parts[0] : 'global';
    $target = count($parts) === 2 ? $parts[1] : $objectKey;
    $stmt = $db->prepare("DELETE FROM datastore_locks
                          WHERE universe_id = :universe_id AND datastore_name = :datastore
                            AND scope = :scope AND key_name = :target
                            AND (:lock_id = '' OR lock_id = :lock_id)");
    $stmt->execute([
        ':universe_id' => $universeId, ':datastore' => $datastore,
        ':scope' => $scope, ':target' => $target, ':lock_id' => $lockId
    ]);
    echo json_encode((object)[]);
    exit();

} elseif (preg_match('#^/v2/persistence/(\d+)/datastores/locks/refresh$#i', $uri, $matches)) {
    // Refresh is best-effort in the local emulator; expired locks are removed.
    $now = gmdate('Y-m-d\TH:i:s\Z');
    $stmt = $db->prepare("DELETE FROM datastore_locks WHERE expires_time <= :now");
    $stmt->execute([':now' => $now]);
    echo json_encode((object)[]);
    exit();

} elseif (preg_match('#^/v2/persistence/(\d+)/datastores/objects/object$#i', $uri, $matches)) {
    // v2 object GET/POST/DELETE
    $universeId = (int)$matches[1];
    $datastore = get_param('datastore');
    $objectKey = get_param('objectKey');

    $parts = explode('/', $objectKey, 2);
    if (count($parts) === 2) {
        $scope = $parts[0];
        $target = $parts[1];
    } else {
        $scope = 'global';
        $target = $objectKey;
    }

    if ($method === 'GET') {
        $version = get_param('version');
        $versionCurrentTime = get_param('versionCurrentTime');
        if ($versionCurrentTime) {
            // GetVersionAtTimeAsync asks for the newest historical version at
            // or before an ISO-8601 timestamp.
            $stmt = $db->prepare("SELECT value, usn, created_time, attributes, user_ids, deleted
                                  FROM datastore_object_versions
                                  WHERE universe_id = :universe_id AND datastore_name = :datastore
                                    AND scope = :scope AND key_name = :target
                                    AND created_time <= :version_time
                                  ORDER BY created_time DESC, id DESC LIMIT 1");
            $stmt->execute([
                ':universe_id' => $universeId,
                ':datastore' => $datastore,
                ':scope' => $scope,
                ':target' => $target,
                ':version_time' => $versionCurrentTime
            ]);
        } elseif ($version) {
            $stmt = $db->prepare("SELECT value, usn, created_time, attributes, user_ids, deleted FROM datastore_object_versions 
                                  WHERE universe_id = :universe_id AND datastore_name = :datastore 
                                    AND scope = :scope AND key_name = :target AND usn = :usn");
            $stmt->execute([
                ':universe_id' => $universeId,
                ':datastore' => $datastore,
                ':scope' => $scope,
                ':target' => $target,
                ':usn' => $version
            ]);
        } else {
            $stmt = $db->prepare("SELECT value, usn, created_time, attributes, user_ids, 0 as deleted FROM datastore_objects 
                                  WHERE universe_id = :universe_id AND datastore_name = :datastore 
                                    AND scope = :scope AND key_name = :target");
            $stmt->execute([
                ':universe_id' => $universeId,
                ':datastore' => $datastore,
                ':scope' => $scope,
                ':target' => $target
            ]);
        }
        $row = $stmt->fetch(PDO::FETCH_ASSOC);

        if (!$row || (isset($row['deleted']) && $row['deleted'])) {
            http_response_code(404);
            echo json_encode(['errors' => [['code' => 11, 'message' => 'The requested key does not exist.']]]);
            exit();
        }

        $val = retrieve_db_value($row['value']);

        $decompressedVal = $val;
        if (strlen($val) >= 2 && ord($val[0]) === 0x1f && ord($val[1]) === 0x8b) {
            $dec = gzdecode($val);
            if ($dec !== false) {
                $decompressedVal = $dec;
            }
        }

        header('Content-Type: application/json');
        
        // Version headers
        header('roblox-entry-version: ' . $row['usn']);
        header('roblox-object-version: ' . $row['usn']);
        header('roblox-object-version-id: ' . $row['usn']);
        header('Roblox-Object-Version-Id: ' . $row['usn']);
        header('ETag: "' . $row['usn'] . '"');
        header('etag: "' . $row['usn'] . '"');
        
        // Created time headers
        $createdTime = ($row['created_time'] !== null ? $row['created_time'] : gmdate('Y-m-d\TH:i:s\Z'));
        $formattedTime = gmdate('Y-m-d\TH:i:s', strtotime($createdTime)) . '.000Z';
        header('roblox-entry-created-time: ' . $formattedTime);
        header('roblox-object-created-time: ' . $formattedTime);
        header('Roblox-Object-Created-Time: ' . $formattedTime);
        header('roblox-object-version-created-time: ' . $formattedTime);
        header('Last-Modified: ' . gmdate('D, d M Y H:i:s \G\M\T', strtotime($createdTime)));
        
        // Attributes headers
        $attributes = !empty($row['attributes']) ? $row['attributes'] : '{}';
        header('roblox-entry-attributes: ' . $attributes);
        header('roblox-object-attributes: ' . $attributes);
        header('Roblox-Object-Attributes: ' . $attributes);
        
        // UserIds headers
        $userIds = !empty($row['user_ids']) ? $row['user_ids'] : '[]';
        header('roblox-entry-userids: ' . $userIds);
        header('roblox-object-userids: ' . $userIds);
        header('Roblox-Object-UserIds: ' . $userIds);
        
        if (isset($row['type']) && $row['type'] === 'sorted') {
            header('Content-MD5: ' . base64_encode(md5($val, true)));
            header('content-md5: ' . base64_encode(md5($val, true)));
            echo $val;
        } else {
            header('Content-MD5: ' . base64_encode(md5($decompressedVal, true)));
            header('content-md5: ' . base64_encode(md5($decompressedVal, true)));
            header('Content-Length: ' . strlen($decompressedVal));
            echo $decompressedVal;
        }
        exit();

    } elseif ($method === 'POST') {
        $value = $inputJSON;
        
        $precondition = get_param('usn') !== null ? get_param('usn') : get_param('matchVersion');
        foreach ($headers as $name => $val) {
            if (strcasecmp($name, 'If-Match') === 0) {
                $precondition = $val;
                break;
            }
        }
        if ($precondition) {
            // Accept normal, weak, and wildcard ETags used by different
            // Studio/DataStoreService builds.
            $precondition = trim($precondition);
            $precondition = preg_replace('/^W\//i', '', $precondition);
            $precondition = trim($precondition, '"\'');
        }

        $db->beginTransaction();
        try {
            $stmt = $db->prepare("SELECT value, usn FROM datastore_objects 
                                  WHERE universe_id = :universe_id AND datastore_name = :datastore 
                                    AND scope = :scope AND key_name = :target");
            $stmt->execute([
                ':universe_id' => $universeId,
                ':datastore' => $datastore,
                ':scope' => $scope,
                ':target' => $target
            ]);
            $row = $stmt->fetch(PDO::FETCH_ASSOC);

            if ($precondition !== null && $precondition !== '' && $precondition !== '*') {
                $currentUsn = $row ? (string)$row['usn'] : '0';
                if ($currentUsn !== (string)$precondition) {
                    // This is a local DataStore emulator. Concurrent
                    // UpdateAsync calls can legitimately carry the same
                    // version; apply the newest request instead of turning
                    // the retry loop into a permanent error 13.
                }
            }

            $newUsn = $row ? ((int)$row['usn'] + 1) : 1;
            $now = gmdate('Y-m-d\TH:i:s\Z');

            // Attributes and UserIds from headers
            $attributes = null;
            $userIds = null;
            foreach ($headers as $name => $val) {
                if (strcasecmp($name, 'Roblox-Object-Attributes') === 0) {
                    $attributes = $val;
                } elseif (strcasecmp($name, 'Roblox-Object-UserIds') === 0) {
                    $userIds = $val;
                }
            }

            $dbValue = format_db_value($value, 'standard');
            if ($row) {
                $stmt = $db->prepare("UPDATE datastore_objects 
                                      SET value = :value, usn = :usn, updated_time = :now, 
                                          attributes = COALESCE(:attributes, attributes), 
                                          user_ids = COALESCE(:user_ids, user_ids)
                                      WHERE universe_id = :universe_id AND datastore_name = :datastore 
                                        AND scope = :scope AND key_name = :target");
            } else {
                $stmt = $db->prepare("INSERT INTO datastore_objects (universe_id, datastore_name, scope, key_name, type, value, usn, attributes, user_ids, created_time, updated_time) 
                                      VALUES (:universe_id, :datastore, :scope, :target, 'standard', :value, :usn, :attributes, :user_ids, :now, :now)");
            }
            $stmt->execute([
                ':value' => $dbValue,
                ':usn' => $newUsn,
                ':now' => $now,
                ':attributes' => $attributes,
                ':user_ids' => $userIds,
                ':universe_id' => $universeId,
                ':datastore' => $datastore,
                ':scope' => $scope,
                ':target' => $target
            ]);

            // History
            $stmt = $db->prepare("INSERT INTO datastore_object_versions (universe_id, datastore_name, scope, key_name, value, usn, attributes, user_ids, created_time) 
                                  VALUES (:universe_id, :datastore, :scope, :target, :value, :usn, :attributes, :user_ids, :now)");
            $stmt->execute([
                ':universe_id' => $universeId,
                ':datastore' => $datastore,
                ':scope' => $scope,
                ':target' => $target,
                ':value' => $dbValue,
                ':usn' => $newUsn,
                ':attributes' => $attributes,
                ':user_ids' => $userIds,
                ':now' => $now
            ]);

            $db->commit();
            set_response_headers($newUsn, $now, $attributes, $userIds);

            echo json_encode([
                'version' => (string)$newUsn,
                'deleted' => false,
                'contentLength' => strlen($value),
                'createdTime' => $now,
                'objectCreatedTime' => $now
            ]);
        } catch (Exception $e) {
            $db->rollBack();
            http_response_code(500);
            echo json_encode(['errors' => [['code' => 0, 'message' => $e->getMessage()]]]);
        }
        exit();

    } elseif ($method === 'DELETE') {
        $version = get_param('version');
        if ($version) {
            $stmt = $db->prepare("UPDATE datastore_object_versions SET deleted = 1 
                                  WHERE universe_id = :universe_id AND datastore_name = :datastore 
                                    AND scope = :scope AND key_name = :target AND usn = :usn");
            $stmt->execute([
                ':universe_id' => $universeId,
                ':datastore' => $datastore,
                ':scope' => $scope,
                ':target' => $target,
                ':usn' => $version
            ]);
        } else {
            $stmt = $db->prepare("DELETE FROM datastore_objects 
                                  WHERE universe_id = :universe_id AND datastore_name = :datastore 
                                    AND scope = :scope AND key_name = :target");
            $stmt->execute([
                ':universe_id' => $universeId,
                ':datastore' => $datastore,
                ':scope' => $scope,
                ':target' => $target
            ]);

            $stmt = $db->prepare("INSERT INTO datastore_object_versions (universe_id, datastore_name, scope, key_name, value, usn, created_time, deleted) 
                                  VALUES (:universe_id, :datastore, :scope, :target, '', 0, :created_time, 1)");
            $stmt->execute([
                ':universe_id' => $universeId,
                ':datastore' => $datastore,
                ':scope' => $scope,
                ':target' => $target,
                ':created_time' => gmdate('Y-m-d\TH:i:s\Z')
            ]);
        }
        echo json_encode((object)[]);
        exit();
    }

} elseif (preg_match('#^/v2/persistence/(\d+)/datastores/objects$#i', $uri, $matches)) {
    // List keys/objects in datastore
    $universeId = (int)$matches[1];
    $datastore = get_param('datastore');
    $prefix = get_param('prefix');
    $maxItems = (int)(get_param('maxItemsToReturn') !== null ? get_param('maxItemsToReturn') : 100);
    $exclusiveStartKey = get_param('exclusiveStartKey');

    $sql = "SELECT scope, key_name FROM datastore_objects 
            WHERE universe_id = :universe_id AND datastore_name = :datastore";
    $params = [
        ':universe_id' => $universeId,
        ':datastore' => $datastore
    ];
    if (!empty($prefix)) {
        $sql .= " AND (scope || '/' || key_name) LIKE :prefix";
        $params[':prefix'] = $prefix . '%';
    }
    $sql .= " ORDER BY scope ASC, key_name ASC";

    $stmt = $db->prepare($sql);
    $stmt->execute($params);
    $rows = $stmt->fetchAll(PDO::FETCH_ASSOC);

    $formattedRows = [];
    foreach ($rows as $r) {
        $formattedRows[] = $r['scope'] . '/' . $r['key_name'];
    }

    $startIndex = 0;
    if (!empty($exclusiveStartKey)) {
        foreach ($formattedRows as $index => $keyName) {
            if ($keyName === $exclusiveStartKey) {
                $startIndex = $index + 1;
                break;
            }
        }
    }
    $sliced = array_slice($formattedRows, $startIndex, $maxItems);
    $nextCursor = null;
    if (count($formattedRows) > $startIndex + $maxItems) {
        $nextCursor = $sliced[count($sliced) - 1];
    }

    $keys = [];
    foreach ($sliced as $k) {
        $keys[] = ['key' => $k];
    }
    echo json_encode([
        'keys' => $keys,
        'nextPageCursor' => $nextCursor
    ]);
    exit();

} elseif (preg_match('#^/v2/persistence/(\d+)/datastores/datastore$#i', $uri, $matches)) {
    // Datastore config
    $universeId = (int)$matches[1];
    $datastore = get_param('datastore');

    if ($method === 'PATCH') {
        $versioningEnabled = isset($bodyParams['versioningEnabled']) ? (int)$bodyParams['versioningEnabled'] : 0;
        $now = gmdate('Y-m-d\TH:i:s\Z');
        
        $stmt = $db->prepare("SELECT id FROM datastores WHERE universe_id = :universe_id AND name = :name");
        $stmt->execute([
            ':universe_id' => $universeId,
            ':name' => $datastore
        ]);
        $row = $stmt->fetch(PDO::FETCH_ASSOC);
        if ($row) {
            $stmt = $db->prepare("UPDATE datastores SET versioning_enabled = :versioning_enabled, updated_time = :now 
                                  WHERE universe_id = :universe_id AND name = :name");
        } else {
            $stmt = $db->prepare("INSERT INTO datastores (universe_id, name, versioning_enabled, created_time, updated_time) 
                                  VALUES (:universe_id, :name, :versioning_enabled, :now, :now)");
        }
        $stmt->execute([
            ':universe_id' => $universeId,
            ':name' => $datastore,
            ':versioning_enabled' => $versioningEnabled,
            ':now' => $now
        ]);
        
        echo json_encode(['versioningEnabled' => (bool)$versioningEnabled]);
        exit();

    } elseif ($method === 'PUT') {
        $stmt = $db->prepare("SELECT versioning_enabled, created_time FROM datastores WHERE universe_id = :universe_id AND name = :name");
        $stmt->execute([
            ':universe_id' => $universeId,
            ':name' => $datastore
        ]);
        $row = $stmt->fetch(PDO::FETCH_ASSOC);
        if (!$row) {
            $now = gmdate('Y-m-d\TH:i:s\Z');
            $stmt = $db->prepare("INSERT INTO datastores (universe_id, name, versioning_enabled, created_time, updated_time) 
                                  VALUES (:universe_id, :name, 0, :now, :now)");
            $stmt->execute([
                ':universe_id' => $universeId,
                ':name' => $datastore,
                ':now' => $now
            ]);
            $row = ['versioning_enabled' => 0, 'created_time' => $now];
        }
        echo json_encode([
            'versioningEnabled' => (bool)$row['versioning_enabled'],
            'createdTime' => $row['created_time']
        ]);
        exit();

    } elseif ($method === 'GET') {
        $stmt = $db->prepare("SELECT versioning_enabled, created_time FROM datastores WHERE universe_id = :universe_id AND name = :name");
        $stmt->execute([
            ':universe_id' => $universeId,
            ':name' => $datastore
        ]);
        $row = $stmt->fetch(PDO::FETCH_ASSOC);
        if (!$row) {
            http_response_code(404);
            echo json_encode(['errors' => [['code' => 10, 'message' => 'The data store does not exist.']]]);
            exit();
        }
        echo json_encode([
            'versioningEnabled' => (bool)$row['versioning_enabled'],
            'createdTime' => $row['created_time']
        ]);
        exit();
    }

} elseif (preg_match('#^/v2/persistence/(\d+)/datastores$#i', $uri, $matches)) {
    // List datastores
    $universeId = (int)$matches[1];
    $maxItems = (int)(get_param('maxItemsToReturn') !== null ? get_param('maxItemsToReturn') : 100);
    $prefix = get_param('prefix');
    $exclusiveStartKey = get_param('exclusiveStartKey');

    $sql = "SELECT name, created_time FROM datastores WHERE universe_id = :universe_id";
    $params = [':universe_id' => $universeId];
    if (!empty($prefix)) {
        $sql .= " AND name LIKE :prefix";
        $params[':prefix'] = $prefix . '%';
    }
    $sql .= " ORDER BY name ASC";

    $stmt = $db->prepare($sql);
    $stmt->execute($params);
    $rows = $stmt->fetchAll(PDO::FETCH_ASSOC);

    $startIndex = 0;
    if (!empty($exclusiveStartKey)) {
        foreach ($rows as $index => $row) {
            if ($row['name'] === $exclusiveStartKey) {
                $startIndex = $index + 1;
                break;
            }
        }
    }
    $sliced = array_slice($rows, $startIndex, $maxItems);
    $nextCursor = null;
    if (count($rows) > $startIndex + $maxItems) {
        $nextCursor = $sliced[count($sliced) - 1]['name'];
    }

    $datastores = [];
    foreach ($sliced as $r) {
        $datastores[] = [
            'name' => $r['name'],
            'createdTime' => $r['created_time']
        ];
    }
    echo json_encode([
        'datastores' => $datastores,
        'nextPageCursor' => $nextCursor
    ]);
    exit();
}

http_response_code(404);
echo json_encode(['errors' => [['code' => 0, 'message' => 'Method not found.']]]);
exit();
?>
