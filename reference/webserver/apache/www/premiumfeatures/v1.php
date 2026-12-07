<?php
header('Content-Type: application/json');
// /v1/users/<userId>/validate-membership — always return false (no premium)
http_response_code(200);
die('{"isPremium":false}');
