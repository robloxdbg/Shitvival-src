<?php
// ---------------------------------------------------------------
// batch.php  —  /v1/assets/batch
// Resolves asset locations by pointing clients back to asset.php.
// All actual fetching, caching, and cookie logic lives in asset.php.
// ---------------------------------------------------------------
date_default_timezone_set('UTC');
header('Content-Type: application/json');

// ---------------------------------------------------------------
// Config
// ---------------------------------------------------------------
$host                 = 'assetdelivery.rbolock.tk';
$placeIdToImpersonate = "0";

// ---------------------------------------------------------------
// Read + decompress request body
// ---------------------------------------------------------------
$body = file_get_contents('php://input');

if (strlen($body) >= 2 && ord($body[0]) === 0x1f && ord($body[1]) === 0x8b) {
    $decoded = @gzdecode($body);
    if ($decoded !== false) $body = $decoded;
}

// JSON_BIGINT_AS_STRING prevents 64-bit asset IDs from being
// mangled into floats by json_decode before we ever see them.
$requests = json_decode($body, true, 512, JSON_BIGINT_AS_STRING);
if (!$requests || !is_array($requests)) {
    http_response_code(400);
    die('[]');
}

// ---------------------------------------------------------------
// Material / DXT accept headers
// ---------------------------------------------------------------
$materialFormats = array(
    "rbx-format/color_dxt",
    "rbx-format/spec_dxt",
    "rbx-format/norm_dxt",
    "ktx/dxt",
);

// ---------------------------------------------------------------
// Process each request
// ---------------------------------------------------------------
$results = array();

foreach ($requests as $request) {
    $id        = isset($request['assetId'])   ? (string)$request['assetId']   : null;
    $version   = isset($request['version'])   ? (string)$request['version']   : null;
    $requestId = isset($request['requestId']) ? $request['requestId']          : "0";
    $accept    = isset($request['accept'])    ? (string)$request['accept']     : '*/*';

    $contentRepList = isset($request['contentRepresentationPriorityList'])
        ? (string)$request['contentRepresentationPriorityList'] : null;
    // JSON true would stringify as "1"
    $doNotFallback  = isset($request['doNotFallbackToBaselineRepresentation'])
        ? (($request['doNotFallbackToBaselineRepresentation'] === true
            || strtolower((string)$request['doNotFallbackToBaselineRepresentation']) === 'true') ? 'true' : 'false')
        : null;
    $assetResolutionMode = isset($request['assetResolutionMode'])
        ? (string)$request['assetResolutionMode'] : null;

    // Validate asset ID — must be a positive integer string
    if (!$id || !preg_match('/^[1-9][0-9]*$/', $id)) {
        error_log("batch.php: invalid asset ID: " . var_export($id, true));
        $results[] = array(
            "requestId"    => $requestId,
            "errorCode"    => 1,
            "errorMessage" => "Invalid asset ID",
        );
        continue;
    }

    $isItMaterial = in_array($accept, $materialFormats);

    // Build the location URL pointing to our asset.php
    $url = "https://" . $host . "/v1/asset/?id=" . $id;

    // Every param asset.php keys its cache on, encoded: the base64 lists carry
    // "+" and "=", and an unencoded "+" arrives at asset.php as a space.
    // accept goes as a query param so asset.php can key the material cache.
    if ($isItMaterial)                 $url .= "&accept=" . rawurlencode($accept);
    if ($version !== null)             $url .= "&version=" . rawurlencode($version);
    if ($contentRepList !== null)      $url .= "&contentRepresentationPriorityList=" . rawurlencode($contentRepList);
    if ($doNotFallback !== null)       $url .= "&doNotFallbackToBaselineRepresentation=" . $doNotFallback;
    if ($assetResolutionMode !== null) $url .= "&assetResolutionMode=" . rawurlencode($assetResolutionMode);

    $results[] = array(
        "requestId"            => $requestId,
        "location"             => $url,
        "IsHashDynamic"        => false,
        "IsCopyrightProtected" => false,
        "isArchived"           => false,
    );
}

http_response_code(200);
echo json_encode($results);
?>