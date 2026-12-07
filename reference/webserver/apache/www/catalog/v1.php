<?php
header('Content-Type: application/json');

$uri = strtok($_SERVER['REQUEST_URI'], '?');

// /v1/catalog/metadata
if (strpos($uri, '/v1/catalog/metadata') === 0) {
    http_response_code(200);
    die('{"numberOfCatalogItemsToDisplayOnSplash":18,"numberOfCatalogItemsToDisplayOnSplashV2":18,"isCatalogSortsFromApiEnabled":false}');
}

// Inspect & Buy follows the local look response with this batch request.  The
// descriptive fields were already supplied by look-api; these records provide
// the additional catalog state and, importantly, complete the loading state.
if ($uri === '/v1/catalog/items/details') {
    $body = json_decode(file_get_contents('php://input'), true, 512, JSON_BIGINT_AS_STRING);
    $requestedItems = is_array(isset($body['items']) ? $body['items'] : null)
        ? $body['items']
        : array();
    $data = array();

    foreach ($requestedItems as $requestedItem) {
        if (!is_array($requestedItem) || !isset($requestedItem['id'])) continue;
        $id = (string)$requestedItem['id'];
        if (!preg_match('/^\d+$/', $id)) continue;

        $itemType = isset($requestedItem['itemType']) && (int)$requestedItem['itemType'] === 2
            ? 'Bundle'
            : 'Asset';
        $data[] = array(
            'id' => $id,
            'itemType' => $itemType,
            'isPurchasable' => false,
            'price' => 0,
            'hasResellers' => false,
            'collectibleItemId' => null,
            'itemRestrictions' => array(),
            'saleLocationType' => null,
            'unitsAvailableForConsumption' => 0,
            'totalQuantity' => 0,
            'lowestResalePrice' => 0,
            'isOffSale' => true,
            'favoriteCount' => 0,
            'priceStatus' => 'OffSale',
        );
    }

    http_response_code(200);
    die(json_encode(array('data' => $data), JSON_UNESCAPED_SLASHES));
}

http_response_code(200);
die('{}');
