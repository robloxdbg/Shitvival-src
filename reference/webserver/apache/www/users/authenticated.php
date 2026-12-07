<?php
header('Content-Type: application/json');
require_once dirname(__FILE__) . '/../config/user.php';
$user = localUserConfig();
echo json_encode(array(
    'id' => $user['id'],
    'name' => $user['username'],
    'displayName' => $user['displayName']
));
