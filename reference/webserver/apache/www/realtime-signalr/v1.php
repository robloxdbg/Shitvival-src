<?php
header('Content-Type: application/json');

$uri = strtok($_SERVER['REQUEST_URI'], '?');

// PHP-only HTTP compatibility for the CSM router used by 0.735 Studio.
// A normal PHP request cannot keep a SignalR/WebSocket connection alive.
if ($uri === '/v1/router/negotiate') {
    http_response_code(200);
    die(json_encode([
        'negotiateVersion' => 1,
        'connectionId' => 'rbolock-csm',
        'connectionToken' => 'rbolock-csm',
        'availableTransports' => [
            [
                'transport' => 'WebSockets',
                'transferFormats' => ['Text', 'Binary']
            ],
            [
                'transport' => 'LongPolling',
                'transferFormats' => ['Text', 'Binary']
            ]
        ]
    ]));
}

if ($uri === '/v1/router') {
    http_response_code(200);
    die('{}');
}

http_response_code(200);
die('{}');
