<?php
header('Content-Type: application/json');

$receiptPath = dirname(__FILE__) . '/../apis/pending-receipts.json';
$receipts = array();
if (is_file($receiptPath)) {
    $decoded = json_decode(file_get_contents($receiptPath), true);
    if (is_array($decoded)) $receipts = $decoded;
}

$playerId = isset($_GET['PlayerId']) ? (string)$_GET['PlayerId']
    : (isset($_GET['playerId']) ? (string)$_GET['playerId'] : '');
$placeId = isset($_GET['PlaceId']) ? (string)$_GET['PlaceId']
    : (isset($_GET['placeId']) ? (string)$_GET['placeId'] : '');

$transactions = array();
foreach ($receipts as $receipt) {
    if (!is_array($receipt)) continue;
    $storedPlayerId = isset($receipt['playerId']) ? (string)$receipt['playerId'] : '';
    // Polling must never transfer ownership to another player.
    if ($playerId === '' || $storedPlayerId !== $playerId) continue;
    if ($placeId !== '' && isset($receipt['placeId']) && (string)$receipt['placeId'] !== '0'
        && (string)$receipt['placeId'] !== $placeId) continue;
    $productId = isset($receipt['productId']) ? (string)$receipt['productId'] : '0';
    $transactions[] = array(
        // The 0.735 legacy client parses this endpoint as a root array and
        // buildReceiptInfoFromJson reads these names in lower camel case.
        'playerId' => $playerId !== '' ? (int)$playerId : (int)$storedPlayerId,
        'placeId' => isset($receipt['placeId']) ? (int)$receipt['placeId'] : 0,
        'receipt' => isset($receipt['receipt']) ? (string)$receipt['receipt'] : '',
        'productId' => (int)$productId,
        'currencyType' => isset($receipt['currencyType']) ? (string)$receipt['currencyType'] : 'Robux',
        'currencySpent' => isset($receipt['currencySpent']) ? (int)$receipt['currencySpent'] : 1,
        'receiptType' => 'DeveloperProduct',
        'action' => '',
        'actionArgs' => array(
            // 0.735 rebuilds these receipt fields from actionArgs. Values
            // are strings because the client converts them from text.
            array('Key' => 'productId', 'Value' => $productId),
            array('Key' => 'currencyTypeId', 'Value' => '1'),
            array('Key' => 'unitPrice', 'Value' => isset($receipt['currencySpent']) ? (string)(int)$receipt['currencySpent'] : '1')
        )
    );
}

http_response_code(200);
die(json_encode($transactions));
?>
