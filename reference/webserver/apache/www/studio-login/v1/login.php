<?php
require_once dirname(__FILE__) . '/../../config/user.php';
$user = localUserConfig();
$ROBLOSECURITY = "REDACTED";

$RBXID = "REDACTED";

setcookie(".ROBLOSECURITY", $ROBLOSECURITY, time()+1209600); //expire in 2 weeks
setcookie(".RBXID", $RBXID, time()+1209600);
?>
<?php echo json_encode(array(
    'user' => array(
        'UserId' => $user['id'],
        'Username' => $user['username'],
        'AgeBracket' => 0,
        'Roles' => array(),
        'Email' => array('value' => '', 'isVerified' => false),
        'IsBanned' => false,
        'DisplayName' => $user['displayName']
    ),
    'userAgreements' => array()
)); ?>
