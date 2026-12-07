<?php
header('Content-Type: application/json');

$userId = isset($_GET['userId']) ? $_GET['userId'] : null;
$file = __DIR__ . "/avatars/" . $userId . ".json";

if ($userId && file_exists($file)) {
    echo file_get_contents($file);
} else {
    echo file_get_contents(__DIR__ . "/avatars/default.json");
}
?>