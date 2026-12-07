'use strict';


(() => {
  const $app = document.getElementById('app');
  const BASE = location.pathname.startsWith('/__admin') ? '/__admin' : '';
  
  const pathNow = () => { let p = location.pathname; if (BASE && (p === BASE || p.startsWith(BASE + '/'))) p = p.slice(BASE.length) || '/'; return p.replace(/\/+$/, '') || '/'; };
  const MAIN = location.protocol + '//' + location.host.replace(/^admin\./i, ''); 
  let me = null, csrf = '';

  
  const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const h = (html) => { const t = document.createElement('template'); t.innerHTML = html.trim(); return t.content.firstElementChild; };
  const ico = {
    search: '<svg class="material-ico" viewBox="0 0 24 24"><path d="M15.5 14h-.79l-.28-.27A6.47 6.47 0 0 0 16 9.5 6.5 6.5 0 1 0 9.5 16c1.61 0 3.09-.59 4.23-1.57l.27.28v.79l5 4.99L20.49 19l-4.99-5zm-6 0C7.01 14 5 11.99 5 9.5S7.01 5 9.5 5 14 7.01 14 9.5 11.99 14 9.5 14z"/></svg>',
    down: '<svg class="material-ico" viewBox="0 0 24 24"><path d="M7.41 8.59 12 13.17l4.59-4.58L18 10l-6 6-6-6z"/></svg>',
    up: '<svg class="material-ico" viewBox="0 0 24 24"><path d="M7.41 15.41 12 10.83l4.59 4.58L18 14l-6-6-6 6z"/></svg>',
    left: '<svg class="material-ico" viewBox="0 0 24 24"><path d="M15.41 7.41 14 6l-6 6 6 6 1.41-1.41L10.83 12z"/></svg>',
    caret: '<svg class="material-ico" viewBox="0 0 24 24"><path d="m7 10 5 5 5-5z"/></svg>',
    hour: '<svg class="material-ico" viewBox="0 0 24 24"><path d="M6 2v6h.01L6 8.01 10 12l-4 4 .01.01H6V22h12v-5.99h-.01L18 16l-4-4 4-3.99-.01-.01H18V2H6z"/></svg>',
    info: '<svg class="material-ico" viewBox="0 0 24 24"><path d="M11 7h2v2h-2zm0 4h2v6h-2zm1-9C6.48 2 2 6.48 2 12s4.48 10 10 10 10-4.48 10-10S17.52 2 12 2zm0 18c-4.41 0-8-3.59-8-8s3.59-8 8-8 8 3.59 8 8-3.59 8-8 8z"/></svg>',
    ok: '<svg class="material-ico" viewBox="0 0 24 24"><path d="M16.59 7.58 10 14.17l-3.59-3.58L5 12l5 5 8-8zM12 2C6.48 2 2 6.48 2 12s4.48 10 10 10 10-4.48 10-10S17.52 2 12 2zm0 18c-4.42 0-8-3.58-8-8s3.58-8 8-8 8 3.58 8 8-3.58 8-8 8z"/></svg>',
    err: '<svg class="material-ico" viewBox="0 0 24 24"><path d="M11 15h2v2h-2zm0-8h2v6h-2zm.99-5C6.47 2 2 6.48 2 12s4.47 10 9.99 10C17.52 22 22 17.52 22 12S17.52 2 11.99 2zM12 20c-4.42 0-8-3.58-8-8s3.58-8 8-8 8 3.58 8 8-3.58 8-8 8z"/></svg>',
    ext: '<svg class="material-ico" viewBox="0 0 24 24" style="width:16px;height:16px"><path d="M19 19H5V5h7V3H5a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h14c1.1 0 2-.9 2-2v-7h-2v7zM14 3v2h3.59l-9.83 9.83 1.41 1.41L19 6.41V10h2V3h-7z"/></svg>',
    copy: '<svg class="material-ico" viewBox="0 0 24 24" style="width:18px;height:18px"><path d="M16 1H4c-1.1 0-2 .9-2 2v14h2V3h12V1zm3 4H8c-1.1 0-2 .9-2 2v14c0 1.1.9 2 2 2h11c1.1 0 2-.9 2-2V7c0-1.1-.9-2-2-2zm0 16H8V7h11v14z"/></svg>',
    alert: '<svg class="material-ico" viewBox="0 0 24 24"><path d="M11 15h2v2h-2zm0-8h2v6h-2zm.99-5C6.47 2 2 6.48 2 12s4.47 10 9.99 10C17.52 22 22 17.52 22 12S17.52 2 11.99 2zM12 20c-4.42 0-8-3.58-8-8s3.58-8 8-8 8 3.58 8 8-3.58 8-8 8z"/></svg>',
    undo: '<svg class="material-ico" viewBox="0 0 24 24" style="width:20px"><path d="M12.5 8c-2.65 0-5.05.99-6.9 2.6L2 7v9h9l-3.62-3.62c1.39-1.16 3.16-1.88 5.12-1.88 3.54 0 6.55 2.31 7.6 5.5l2.37-.78C21.08 11.03 17.15 8 12.5 8z"/></svg>',
    redo: '<svg class="material-ico" viewBox="0 0 24 24" style="width:20px"><path d="M18.4 10.6C16.55 8.99 14.15 8 11.5 8c-4.65 0-8.58 3.03-9.96 7.22L3.9 16c1.05-3.19 4.05-5.5 7.6-5.5 1.95 0 3.73.72 5.12 1.88L13 16h9V7l-3.6 3.6z"/></svg>',
    x: '<svg class="material-ico" viewBox="0 0 24 24" style="width:20px"><path d="M19 6.41 17.59 5 12 10.59 6.41 5 5 6.41 10.59 12 5 17.59 6.41 19 12 13.41 17.59 19 19 17.59 13.41 12z"/></svg>',
    swap: '<svg class="material-ico" viewBox="0 0 24 24" style="width:20px"><path d="M6.99 11 3 15l3.99 4v-3H14v-2H6.99v-3zM21 9l-3.99-4v3H10v2h7.01v3L21 9z"/></svg>',
    eye: '<svg class="material-ico" viewBox="0 0 24 24" style="width:18px"><path d="M12 4.5C7 4.5 2.73 7.61 1 12c1.73 4.39 6 7.5 11 7.5s9.27-3.11 11-7.5c-1.73-4.39-6-7.5-11-7.5zM12 17c-2.76 0-5-2.24-5-5s2.24-5 5-5 5 2.24 5 5-2.24 5-5 5zm0-8c-1.66 0-3 1.34-3 3s1.34 3 3 3 3-1.34 3-3-1.34-3-3-3z"/></svg>',
  };
  const toast = msg => { const t = h(`<div class="toast">${esc(msg)}</div>`); document.body.append(t); setTimeout(() => t.remove(), 2600); };
  const fmtTime = d => d ? new Date(d).toLocaleString(undefined, { year: 'numeric', month: 'numeric', day: 'numeric', hour: 'numeric', minute: '2-digit' }) : '';

  async function api(path, body, method) {
    const opts = { method: method || (body === undefined ? 'GET' : 'POST'), headers: {}, credentials: 'same-origin' };
    if (body !== undefined) { opts.headers['content-type'] = 'application/json'; opts.body = JSON.stringify(body); }
    if (csrf) opts.headers['x-csrf-token'] = csrf;
    let r = await fetch(BASE + path, opts);
    if (r.status === 403 && r.headers.get('x-csrf-token')) { csrf = r.headers.get('x-csrf-token'); opts.headers['x-csrf-token'] = csrf; r = await fetch(BASE + path, opts); }
    if (r.status === 401 && !path.endsWith('/login')) { go('/login'); throw new Error('Sign in again.'); }
    const t = await r.text(); let j = null; try { j = t ? JSON.parse(t) : {}; } catch { j = { raw: t }; }
    if (!r.ok) throw new Error(j?.errors?.[0]?.message || j?.title || `Request failed (${r.status}).`);
    return j;
  }

  
  const ADMIN = 'toolbox.admins';
  const CATS = [
    { key: 'account', name: 'Account Integrity', emo: '🧯', ops: [
      { key: 'user-lookup', title: 'User Lookup', sub: 'Find accounts by user ID, username or display name.', desc: 'Find accounts by user ID, username or display name (prefix match). Shows balance, activity and moderation status.', roles: [ADMIN, 'toolbox.account_integrity'],
        fields: [{ k: 'by', label: 'Search by', type: 'select', options: [['username', 'Username'], ['displayName', 'Display Name'], ['id', 'User ID']] }, { k: 'query', label: 'Search', req: true, help: 'e.g. Builderman' }] },
      { key: 'moderate-user', title: 'Moderate Account', sub: 'Warn, ban or terminate accounts.', desc: 'Warn, ban (for a number of days) or terminate one or more accounts. The account is sent to its moderation notice on the next page navigation.', write: true, roles: [ADMIN, 'toolbox.moderators'],
        fields: [{ k: 'userIds', label: 'User IDs (comma-separated)', type: 'ids', req: true, help: 'e.g. 1,2,3,4,5' }, { k: 'kind', label: 'Action', type: 'select', options: [['Warning', 'Warning'], ['Ban', 'Ban'], ['Terminate', 'Terminate (permanent)']] },
          { k: 'days', label: 'Ban length (days)', type: 'number', help: 'Bans only. Value between 1 - 3650', show: v => v.kind === 'Ban' }, { k: 'reason', label: 'Reason', req: true, help: 'Shown to the user, e.g. "Harassment"' },
          { k: 'offensiveItem', label: 'Offensive item', help: 'Optional: the content that broke the rules (shown to the user)' }, { k: 'note', label: 'Moderator note', type: 'textarea', help: 'Shown to the user' }] },
      { key: 'lift-moderation', title: 'Lift Moderation', sub: 'End active bans and terminations.', desc: 'Ends every active ban or termination of the given accounts so they can sign in again.', write: true, roles: [ADMIN, 'toolbox.moderators'],
        fields: [{ k: 'userIds', label: 'User IDs (comma-separated)', type: 'ids', req: true }, { k: 'reason', label: 'Reason', help: 'Recorded in the audit trail' }] },
      { key: 'moderation-history', title: 'Moderation History', sub: 'Every moderation action on an account.', desc: 'Lists every warning, ban and termination ever applied to an account.', roles: [ADMIN, 'toolbox.moderators', 'toolbox.account_integrity'],
        fields: [{ k: 'userId', label: 'User ID', type: 'number', req: true }] },
      { key: 'rename-user', title: 'Reset Name', sub: 'Change an inappropriate username or display name.', desc: 'Changes the username and/or display name of an account (for names that break the rules). Leave a field empty to keep it.', write: true, roles: [ADMIN, 'toolbox.moderators'],
        fields: [{ k: 'userId', label: 'User ID', type: 'number', req: true }, { k: 'username', label: 'New username', help: '3-20 letters or digits, one underscore at most' }, { k: 'displayName', label: 'New display name', help: '3-20 characters' }] },
      { key: 'ugc-whitelist', title: 'UGC Upload Whitelist', sub: 'Allow or remove users who may submit UGC accessories from the Creator Hub.', desc: 'Whitelisted users can submit avatar accessories (a Roblox item link, or a .rbxm file) from the Creator Hub. Each submission is reviewed under Tickets, Asset Review - UGC Accessories.', write: true, roles: [ADMIN, 'toolbox.creator_relations'],
        fields: [{ k: 'mode', label: 'Access', type: 'select', options: [['grant', 'Whitelist for UGC uploads'], ['revoke', 'Remove from whitelist']] }, { k: 'userIds', label: 'User Ids', type: 'ids', help: '1, 2, 3, ...' }] },
      { key: 'verified-badge', title: 'Verified Badge Mass Grant or Revoke', sub: 'Grant or revoke verified badges for many users or groups.', desc: 'This operation is for granting or revoking verified badges from multiple users or groups at once.', write: true, roles: [ADMIN, 'toolbox.creator_relations'],
        fields: [{ k: 'mode', label: 'Verified Badge Grant Type', type: 'select', options: [['grant', 'Grant Verified Badges'], ['revoke', 'Revoke Verified Badges']] }, { k: 'reason', label: 'Grant Reason', type: 'select', options: [['Top Developer', 'Top Developer'], ['Influencer', 'Influencer'], ['Brand', 'Brand'], ['Notable Creator', 'Notable Creator'], ['Other', 'Other']] },
          { k: 'userIds', label: 'User Ids', type: 'ids', help: '1, 2, 3, ...' }, { k: 'groupIds', label: 'Group Ids', type: 'ids', help: '1, 2, 3, ...' }] },
    ] },
    { key: 'economy', name: 'Economy', emo: '💰', ops: [
      { key: 'grant-robux', title: 'Robux Grant', sub: 'Add or remove Robux from accounts.', desc: 'Adjusts the Robux balance of one or more accounts. Use a negative amount to remove Robux. Each change is written to the account\'s transaction history as a Roblox admin adjustment.', write: true, roles: [ADMIN, 'toolbox.economy'],
        fields: [{ k: 'userIds', label: 'User IDs (comma-separated)', type: 'ids', req: true }, { k: 'amount', label: 'Amount (R$)', type: 'number', req: true, help: 'Negative to remove' }, { k: 'reason', label: 'Reason', req: true, help: 'Shown in the user\'s transactions' }] },
      { key: 'plus-membership', title: 'Roblox Plus Membership', sub: 'Start or end Roblox Plus for accounts.', desc: 'Starts Roblox Plus for accounts (free, renews monthly with the 450 Robux stipend) or ends it immediately.', write: true, roles: [ADMIN, 'toolbox.economy'],
        fields: [{ k: 'userIds', label: 'User IDs (comma-separated)', type: 'ids', req: true }, { k: 'mode', label: 'Action', type: 'select', options: [['grant', 'Start Roblox Plus'], ['revoke', 'End Roblox Plus']] }] },
      { key: 'create-redeem-codes', title: 'Create Redeem Codes', sub: 'Make codes players can redeem for Robux or an item.', desc: 'Pick what the code gives (Robux or an item), how many players can redeem it, and its name. "One named code" makes a single code with the name you type (for example ryzonrobux) that the chosen number of players can each redeem once. "Several different random codes" makes that many unique random codes, each redeemable by the chosen number of players (usually 1).', write: true, roles: [ADMIN, 'toolbox.economy'],
        fields: [{ k: 'mode', label: 'Code type', type: 'select', options: [['named', 'One named code (you choose the name)'], ['random', 'Several different random codes']] },
          { k: 'name', label: 'Code name (what players type)', req: true, help: '4 to 32 letters or digits, e.g. ryzonrobux', show: v => v.mode !== 'random' },
          { k: 'count', label: 'Number of random codes', type: 'number', help: '1 to 200', show: v => v.mode === 'random' },
          { k: 'type', label: 'Reward', type: 'select', options: [['robux', 'Robux'], ['item', 'Item (asset or bundle)']] },
          { k: 'robux', label: 'Robux amount (R$)', type: 'number', help: 'For a Robux code', show: v => v.type !== 'item' }, { k: 'itemId', label: 'Item ID', type: 'number', help: 'For an item code', show: v => v.type === 'item' },
          { k: 'quantity', label: 'Quantity', type: 'number', help: 'How many players can redeem each code (default 1)' },
          { k: 'expiresInDays', label: 'Expires in (days)', type: 'number', help: 'Empty = never' }, { k: 'note', label: 'Note', help: 'Only visible here' }] },
      { key: 'redeem-codes', title: 'Redeem Codes', sub: 'Look up codes and how often they were used.', desc: 'Lists recently created redeem codes with their use counts.', roles: [ADMIN, 'toolbox.economy'],
        fields: [{ k: 'search', label: 'Code or note contains' }] },
      { key: 'delete-redeem-code', title: 'Delete Redeem Code', sub: 'Remove a code so it can no longer be redeemed.', desc: 'Deletes a redeem code.', write: true, roles: [ADMIN, 'toolbox.economy'],
        fields: [{ k: 'code', label: 'Code', req: true }] },
      { key: 'transactions', title: 'User/Group Transactions', sub: 'Search the Robux ledger of a user or group.', desc: 'Search the Robux transactions of a user or a group, with optional filters.', roles: [ADMIN, 'toolbox.economy', 'toolbox.account_integrity'],
        fields: [{ k: 'userId', label: 'User ID', type: 'number' }, { k: 'groupId', label: 'Group ID', type: 'number' }, { k: 'otherPartyId', label: 'Other Party ID', type: 'number' },
          { k: 'kind', label: 'Transaction', type: 'select', options: [['any', 'Any'], ['Purchase', 'Purchase'], ['Sale', 'Sale'], ['CurrencyPurchase', 'Currency Purchase'], ['PremiumStipend', 'Premium Stipend'], ['GroupPayout', 'Group Payout'], ['Adjustment', 'Roblox admin / Adjustment'], ['Trade', 'Trade'], ['ResalePurchase', 'Resale Purchase'], ['ResaleSale', 'Resale Sale']] },
          { k: 'assetName', label: 'Asset Name' }, { k: 'start', label: 'Start Date', type: 'date' }, { k: 'end', label: 'End Date', type: 'date' }, { k: 'min', label: 'Min Amount', type: 'number' }, { k: 'max', label: 'Max Amount', type: 'number' }] },
    ] },
    { key: 'assets', name: 'Asset Tools', emo: '🎩', ops: [
      { key: 'asset-copy', title: 'Asset Copy', sub: 'Copy Roblox catalog assets into the Marketplace.', desc: 'Copies one or more Roblox assets (hats, clothing, faces, gear, body parts, accessories, emotes, animations...) into this site\'s Marketplace by asset ID. Name, description and type come from Roblox; the 3D content is fetched by the rendering service.', write: true, roles: [ADMIN, 'toolbox.marketplace'],
        alert: 'Assets are read from Roblox when this operation runs. Each Roblox asset is copied once unless duplicates are allowed.',
        fields: [{ k: 'robloxAssetIds', label: 'Roblox Asset IDs (comma-separated)', type: 'ids', req: true, help: 'e.g. 1365767, 1031429' }, { k: 'name', label: 'Name override', help: 'Single asset only; empty uses the Roblox name' }, { k: 'description', label: 'Description override', type: 'textarea', help: 'Single asset only' },
          { k: 'price', label: 'Price (R$)', type: 'number', help: 'Empty = off sale; 0 = free' }, { k: 'limited', label: 'Limited', type: 'select', options: [['none', 'Not limited'], ['limited', 'Limited'], ['limitedu', 'Limited U (serialized)']] },
          { k: 'quantity', label: 'Stock quantity', type: 'number', help: 'Limited U only', show: v => v.limited === 'limitedu' }, { k: 'creatorUserId', label: 'Creator user ID', type: 'number', help: 'Defaults to 1' }, { k: 'allowDuplicate', label: 'Allow copying an asset again', type: 'check' }] },
      { key: 'background-copy', title: 'Profile Background Copy', sub: 'Copy Roblox profile backgrounds, and put one on a profile.', desc: 'Copies profile backgrounds by Roblox asset ID (or those listed on a Roblox user\'s avatar). With a user ID to equip, that user\'s profile shows the first one.', write: true, roles: [ADMIN, 'toolbox.marketplace'],
        fields: [{ k: 'robloxAssetIds', label: 'Background asset IDs (comma-separated)', type: 'ids', help: 'e.g. 121199209890990' }, { k: 'robloxUserId', label: 'Roblox user ID', type: 'number', help: 'Copies the backgrounds Roblox lists for this user' },
          { k: 'equipUserId', label: 'Show on user ID', type: 'number', help: 'A user of this site' }, { k: 'price', label: 'Price (R$)', type: 'number', help: 'Empty = off sale' }, { k: 'creatorUserId', label: 'Creator user ID', type: 'number', help: 'Defaults to 1' }] },
      { key: 'bundle-copy', title: 'Bundle Copy', sub: 'Copy a Roblox bundle with all of its parts.', desc: 'Copies a Roblox bundle (packages, animation packs, heads) by bundle ID: every part that isn\'t on the site yet is copied, then the bundle is created from them.', write: true, roles: [ADMIN, 'toolbox.marketplace'],
        fields: [{ k: 'robloxBundleId', label: 'Roblox Bundle ID', type: 'number', req: true, help: 'e.g. 192' }, { k: 'name', label: 'Name override' }, { k: 'price', label: 'Price (R$)', type: 'number', help: 'Empty = off sale' }] },
      { key: 'item-lookup', title: 'Item Lookup', sub: 'Find Marketplace items by ID, source asset or name.', desc: 'Find Marketplace items and bundles by item ID, the Roblox asset they were copied from, or name.', roles: [ADMIN, 'toolbox.marketplace', 'toolbox.moderators'],
        fields: [{ k: 'query', label: 'Item ID or name', req: true }] },
      { key: 'item-sale', title: 'Item Sale Settings', sub: 'Price, rename or take an item off sale.', desc: 'Sets an item\'s price (empty takes it off sale) and optionally its name and description.', write: true, roles: [ADMIN, 'toolbox.marketplace'],
        fields: [{ k: 'itemId', label: 'Item ID', type: 'number', req: true }, { k: 'price', label: 'Price (R$)', type: 'number', help: 'Empty = off sale' }, { k: 'name', label: 'Name' }, { k: 'description', label: 'Description', type: 'textarea' }] },
      { key: 'asset-takedown', title: 'Asset Takedown', sub: 'Remove items from the Marketplace and avatars.', desc: 'Takes items down: they leave the Marketplace, can no longer be bought and are removed from every avatar wearing them. Owners keep their copies until restored or revoked.', write: true, roles: [ADMIN, 'toolbox.moderators'],
        fields: [{ k: 'itemIds', label: 'Item IDs (comma-separated)', type: 'ids', req: true }, { k: 'reason', label: 'Reason', req: true }] },
      { key: 'asset-restore', title: 'Asset Restore', sub: 'Bring taken-down items back.', desc: 'Restores taken-down items and bundles to the Marketplace.', write: true, roles: [ADMIN, 'toolbox.moderators'],
        fields: [{ k: 'itemIds', label: 'Item IDs (comma-separated)', type: 'ids', req: true }, { k: 'reason', label: 'Reason' }] },
      { key: 'collectible-audit', title: 'Collectible Audit', sub: 'Every copy of a limited item and its owner.', desc: 'Lists every copy of an item with its serial number, owner and resale status, plus RAP and remaining stock.', roles: [ADMIN, 'toolbox.economy', 'toolbox.marketplace'],
        fields: [{ k: 'itemId', label: 'Item ID', type: 'number', req: true }] },
    ] },
    { key: 'inventory', name: 'User Assets', emo: '🎒', ops: [
      { key: 'user-assets', title: 'User Assets', sub: 'Everything an account owns.', desc: 'Lists every item and bundle an account owns, with user asset IDs and serials.', roles: [ADMIN, 'toolbox.account_integrity'],
        fields: [{ k: 'userId', label: 'User ID', type: 'number', req: true }] },
      { key: 'grant-item', title: 'Grant Item', sub: 'Give an item to accounts.', desc: 'Grants an item to one or more accounts. Limited U items get the next serial numbers, up to the item\'s stock.', write: true, roles: [ADMIN, 'toolbox.marketplace'],
        fields: [{ k: 'itemId', label: 'Item ID', type: 'number', req: true }, { k: 'userIds', label: 'User IDs (comma-separated)', type: 'ids', req: true }] },
      { key: 'revoke-item', title: 'Revoke Item', sub: 'Remove copies from inventories.', desc: 'Removes copies by user asset ID (see User Assets). The copies are also taken off avatars and out of open trades.', write: true, roles: [ADMIN, 'toolbox.marketplace'],
        fields: [{ k: 'userAssetIds', label: 'User Asset IDs (comma-separated)', type: 'ids', req: true }] },
      { key: 'asset-transfer', title: 'Asset Transfer', sub: 'Move a copy to another account.', desc: 'Moves one copy (by user asset ID) to another account, e.g. to return a stolen limited.', write: true, roles: [ADMIN, 'toolbox.economy'],
        fields: [{ k: 'userAssetId', label: 'User Asset ID', type: 'number', req: true }, { k: 'toUserId', label: 'Recipient user ID', type: 'number', req: true }] },
    ] },
    { key: 'experiences', name: 'Experiences & Badges', emo: '🎮', ops: [
      { key: 'universe-status', title: 'Universe Status', sub: 'Look up experiences and set them public or private.', desc: 'Look up experiences by universe ID or name, and make one public or private.', write: true, roles: [ADMIN, 'toolbox.moderators'],
        fields: [{ k: 'universeId', label: 'Universe ID', type: 'number' }, { k: 'query', label: 'Name', help: 'Used when no universe ID is given' }, { k: 'set', label: 'Change status', type: 'select', options: [['none', 'Don\'t change'], ['public', 'Public'], ['private', 'Private']] }] },
      { key: 'create-badge', title: 'Create Badge', sub: 'Add a badge to an experience.', desc: 'Creates a badge for an experience. The icon is a Roblox image asset ID.', write: true, roles: [ADMIN],
        fields: [{ k: 'universeId', label: 'Universe ID', type: 'number', req: true }, { k: 'name', label: 'Name', req: true }, { k: 'description', label: 'Description', type: 'textarea' }, { k: 'iconImageAssetId', label: 'Icon image asset ID', type: 'number', help: 'A Roblox image (Image asset type)' }] },
      { key: 'award-badge', title: 'Award Badge', sub: 'Award a badge to accounts.', desc: 'Awards a badge to one or more accounts (accounts that already have it are skipped).', write: true, roles: [ADMIN],
        fields: [{ k: 'badgeId', label: 'Badge ID', type: 'number', req: true }, { k: 'userIds', label: 'User IDs (comma-separated)', type: 'ids', req: true }] },
      { key: 'badge-scrub', title: 'Badge and Game Pass Scrub', sub: 'Edit, scrub or disable a badge.', desc: 'Edits a badge\'s name and description, scrubs it (replaces its text with "[ Content Deleted ]" and removes its icon), or enables/disables it.', write: true, roles: [ADMIN, 'toolbox.moderators'],
        fields: [{ k: 'badgeId', label: 'Badge ID', type: 'number', req: true }, { k: 'scrub', label: 'Scrub content', type: 'check' }, { k: 'name', label: 'Name' }, { k: 'description', label: 'Description', type: 'textarea' }, { k: 'enabled', label: 'Enabled', type: 'select', options: [['keep', 'Don\'t change'], ['enable', 'Enable'], ['disable', 'Disable']] }] },
    ] },
    { key: 'messages', name: 'Messages', emo: '✉️', ops: [
      { key: 'send-message', title: 'Send System Message', sub: 'Send an inbox message from Roblox.', desc: 'Sends a message from "Roblox" to the inbox of the given accounts, or of every account.', write: true, roles: [ADMIN, 'toolbox.comms'],
        fields: [{ k: 'audience', label: 'Recipients', type: 'select', options: [['users', 'Specific users'], ['all', 'Every account']] }, { k: 'userIds', label: 'User IDs (comma-separated)', type: 'ids', show: v => v.audience !== 'all' },
          { k: 'subject', label: 'Subject', req: true }, { k: 'body', label: 'Message', type: 'textarea', req: true }] },
      { key: 'user-messages', title: 'User Messages', sub: 'An account\'s inbox.', desc: 'Lists the system messages in an account\'s inbox, with read and archive state.', roles: [ADMIN, 'toolbox.account_integrity'],
        fields: [{ k: 'userId', label: 'User ID', type: 'number', req: true }] },
    ] },
    { key: 'general', name: 'General Tools', emo: '🔧', ops: [
      { key: 'group-lookup', title: 'Group Search', sub: 'Find communities by ID or name.', desc: 'Find communities by group ID or name: owner, members, funds and verification.', roles: [ADMIN, 'toolbox.account_integrity'],
        fields: [{ k: 'query', label: 'Group ID or name', req: true }] },
    ] },
    { key: 'administration', name: 'Administration', emo: '⚙️', last: true, ops: [
      { key: 'toolbox-access', title: 'Toolbox Access', sub: 'Grant or remove Safety Toolbox access.', desc: 'Grants or removes an account\'s access to the Safety Toolbox. Removing access signs the account out.', write: true, roles: [ADMIN],
        fields: [{ k: 'userId', label: 'User ID', type: 'number', req: true }, { k: 'mode', label: 'Access', type: 'select', options: [['grant', 'Grant access'], ['revoke', 'Remove access']] },
          { k: 'department', label: 'Department', type: 'select', show: v => v.mode !== 'revoke', options: [['', 'Choose a department'], ['admins','Administrators (everything)'],['moderators','Moderators'],['account_integrity','Account Integrity'],['creator_relations','Creator Relations'],['economy','Economy'],['marketplace','Marketplace'],['comms','Communications']] },
          { k: 'department2', label: 'Second department (optional)', type: 'select', options: [['', 'None'], ...[['admins','Administrators (everything)'],['moderators','Moderators'],['account_integrity','Account Integrity'],['creator_relations','Creator Relations'],['economy','Economy'],['marketplace','Marketplace'],['comms','Communications']].slice(1)], show: v => v.mode !== 'revoke' }] },
      { key: 'audit-log', title: 'Audit Trail Viewer', sub: 'Every action taken in the Toolbox.', desc: 'Every operation that changed something, who ran it and on what. If it\'s not in the audit, it didn\'t happen.', roles: [ADMIN],
        fields: [{ k: 'adminUserId', label: 'Agent user ID', type: 'number' }, { k: 'action', label: 'Operation key', help: 'e.g. grant-robux' }, { k: 'targetType', label: 'Target type', type: 'select', options: [['any', 'Any'], ['User', 'User'], ['Group', 'Group'], ['CatalogItem', 'Item'], ['UserAsset', 'User asset'], ['Badge', 'Badge'], ['Universe', 'Universe'], ['GroupImage', 'Group image']] }, { k: 'targetId', label: 'Target ID', type: 'number' }] },
    ] },
  ];
  // Departments: staff only see the tools their roles allow (the server enforces the same table).
  let OPS_ALL = null;
  const canRole = r => { const h = (me && me.roles) || ['admins']; return h.includes('admins') || h.includes(r); };
  function applyRoles(roles) {
    const have = new Set(roles || ['admins']);
    if (have.has('admins')) return;
    const ok = o => o.roles.some(r => have.has(r.replace('toolbox.', '')));
    for (const c of CATS) c.ops = c.ops.filter(ok);
    for (let i = CATS.length - 1; i >= 0; i--) if (!CATS[i].ops.length) CATS.splice(i, 1);
    for (const k of Object.keys(OPS)) if (!ok(OPS[k])) delete OPS[k];
  }
  const OPS = Object.fromEntries(CATS.flatMap(c => c.ops.map(o => [o.key, { ...o, cat: c }])));

  
  const ST = { online: ['Online', 'green'], nontoolbox: ['Non-Toolbox work', ''], break: ['Break', 'grey'] };
  const getStatus = () => { try { return JSON.parse(localStorage.getItem('stbx.status')) || { s: 'online', t: Date.now() }; } catch { return { s: 'online', t: Date.now() }; } };
  const setStatus = s => { try { localStorage.setItem('stbx.status', JSON.stringify({ s, t: Date.now() })); } catch {} };
  const clock = ms => { const s = Math.floor(ms / 1000); return `${String(Math.floor(s / 3600)).padStart(2, '0')}:${String(Math.floor(s / 60) % 60).padStart(2, '0')}:${String(s % 60).padStart(2, '0')}`; };
  setInterval(() => { const el = document.getElementById('st-clock'); if (el) el.textContent = clock(Date.now() - getStatus().t); }, 1000);

  
  function appbar(active) {
    const st = getStatus(); const [label, color] = ST[st.s] || ST.online;
    const tab = (k, text, href) => `<a href="${href}" data-link class="${active === k ? 'active' : ''}">${text}</a>`;
    return `<header class="appbar">
      <a class="logo" href="/investigation" data-link><span class="l1">SAFETY</span><span class="l2">TOOLB<i class="tile"></i>X</span></a>
      <button class="collapse-btn" id="collapse" title="Collapse menu">${ico.left}</button>
      <nav class="nav">${tab('overview', 'Overview', '/overview')}
        <div class="menu"><a href="#" id="tickets-menu" class="${active === 'tickets' ? 'active' : ''}">Tickets ${ico.caret}</a>
          <div class="dropdown" id="tickets-dd"><div class="sec">Queues</div>${canRole("moderators") ? `<a href="/tickets/asset-review" data-link>Asset Review - Community Images</a>` : ""}${canRole("creator_relations") ? `<a href="/tickets/ugc" data-link>Asset Review - UGC Accessories</a>` : ""}</div></div>
        ${tab('investigation', 'Investigation', '/investigation')}${tab('administration', 'Administration', '/administration')}${tab('training', 'Training', '/training')}</nav>
      <div class="agent" id="agent"><span style="opacity:.95">${ico.alert}</span><img src="${BASE}/api/headshot" alt="" onerror="this.replaceWith(Object.assign(document.createElement('span'),{className:'ph'}))">
        <div class="who"><b>${esc(me.name)}</b><span><i class="dot ${color}"></i>${label} <span id="st-clock">${clock(Date.now() - st.t)}</span></span></div>${ico.caret}
        <div class="dropdown" id="agent-dd"><div class="sec">Status</div>${Object.entries(ST).map(([k, [l, c]]) => `<a href="#" data-status="${k}"><i class="dot ${c}"></i>&nbsp; ${l}</a>`).join('')}
          <div class="sec">Account</div><a href="${MAIN}/users/${me.id}/profile" target="_blank">View profile</a><a href="#" id="logout">Sign out</a></div></div>
    </header>`;
  }
  function wireAppbar() {
    const dd = (btn, menu) => { const b = document.getElementById(btn), m = document.getElementById(menu); b?.addEventListener('click', e => { if (e.target.closest('.dropdown')) return; e.preventDefault(); e.stopPropagation(); document.querySelectorAll('.dropdown.open').forEach(x => x !== m && x.classList.remove('open')); m.classList.toggle('open'); }); };
    dd('tickets-menu', 'tickets-dd'); dd('agent', 'agent-dd');
    document.querySelectorAll('[data-status]').forEach(a => a.addEventListener('click', e => { e.preventDefault(); setStatus(a.dataset.status); render(); }));
    document.getElementById('logout')?.addEventListener('click', async e => { e.preventDefault(); await api('/api/logout', {}).catch(() => {}); me = null; go('/login'); });
    document.getElementById('collapse')?.addEventListener('click', () => { const r = document.querySelector('.rail'); if (r) { r.classList.toggle('collapsed'); try { localStorage.setItem('stbx.rail', r.classList.contains('collapsed') ? '1' : ''); } catch {} } });
  }
  document.addEventListener('click', e => { if (!e.target.closest('.menu, .agent')) document.querySelectorAll('.dropdown.open').forEach(x => x.classList.remove('open')); });

  function rail(section, sel) {
    const collapsed = (() => { try { return localStorage.getItem('stbx.rail') === '1'; } catch { return false; } })();
    const groups = {
      investigation: [{ name: 'Intel Ops', icon: '🏛', href: '/investigation', id: 'ops' }, { name: 'Moderation', icon: '#', open: true, kids: [['Moderate Account', '/investigation/moderate-user'], ['Moderation History', '/investigation/moderation-history'], ['Asset Takedown', '/investigation/asset-takedown']] },
        { name: 'Intel', icon: '👁', open: true, kids: [['User Lookup', '/investigation/user-lookup'], ['User/Group Transactions', '/investigation/transactions']] }],
      administration: [{ name: 'Audit Trail Viewer', icon: '📜', href: '/administration', id: 'audit' }, { name: 'Access Control', icon: '🔐', href: '/administration/access', id: 'access' }, { name: 'Queue Control', icon: '🗂', href: '/administration/queues', id: 'queues' }],
      overview: [{ name: 'Dashboard', icon: '📊', href: '/overview', id: 'dash' }],
      training: [{ name: 'Operations Guide', icon: '📘', href: '/training', id: 'guide' }],
    }[section] || [];
    return `<aside class="rail ${collapsed ? 'collapsed' : ''}">${groups.map(g => g.kids
      ? `<div class="ri" data-toggle><span class="ico">${g.icon}</span>${esc(g.name)}<span class="chev">${g.open ? ico.up : ico.down}</span></div><div class="sub" ${g.open ? '' : 'hidden'}>${g.kids.map(([n, href]) => `<a href="${href}" data-link class="${pathNow() === href ? 'sel' : ''}">${esc(n)}</a>`).join('')}</div>`
      : `<a class="ri ${sel === g.id ? 'sel' : ''}" href="${g.href}" data-link><span class="ico">${g.icon}</span>${esc(g.name)}</a>`).join('')}</aside>`;
  }
  function wireRail() { document.querySelectorAll('[data-toggle]').forEach(t => t.addEventListener('click', () => { const s = t.nextElementSibling; s.hidden = !s.hidden; t.querySelector('.chev').innerHTML = s.hidden ? ico.down : ico.up; })); }

  function page(active, railHtml, mainHtml) {
    $app.innerHTML = appbar(active) + `<div class="shell">${railHtml}<main class="main">${mainHtml}</main></div>`;
    wireAppbar(); wireRail();
  }

  
  function go(path) { history.pushState(null, '', BASE + path); render(); }
  window.addEventListener('popstate', render);
  document.addEventListener('click', e => { const a = e.target.closest('a[data-link]'); if (a && !e.metaKey && !e.ctrlKey) { e.preventDefault(); go(a.getAttribute('href')); } });

  async function render() {
    const p = pathNow();
    if (p === '/login') return renderLogin();
    if (!me) { try { const m = await api('/api/me'); me = m; csrf = m.csrf; applyRoles(m.roles); } catch { return go('/login'); } }
    document.title = 'Safety Toolbox';
    if (p === '/' || p === '/investigation') return renderInvestigation(null);
    let m;
    if ((m = p.match(/^\/investigation\/([a-z-]+)$/))) return renderInvestigation(m[1]);
    if (p === '/overview') return renderOverview();
    if (p.startsWith('/tickets/ugc')) return renderUgc();
    if (p.startsWith('/tickets')) return renderTickets();
    if (p === '/administration') return renderAdmin('audit');
    if (p === '/administration/access') return renderAdmin('access');
    if (p === '/administration/queues') return renderAdmin('queues');
    if (p === '/training') return renderTraining();
    page('investigation', rail('investigation'), `<div class="card wide" style="padding:28px"><h2 style="margin:0 0 6px;font-weight:500">Page not found</h2><a href="/investigation" data-link>Back to Investigation</a></div>`);
  }

  
  function renderLogin() {
    document.title = 'Sign in - Safety Toolbox';
    $app.innerHTML = `<header class="appbar"><span class="logo"><span class="l1">SAFETY</span><span class="l2">TOOLB<i class="tile"></i>X</span></span></header>
      <div class="card login"><h1>Sign in</h1><p>Use your Roblox account. Only accounts with Toolbox access can sign in.</p>
      <form class="form" id="lf">${field({ k: 'username', label: 'Username', req: true })}${field({ k: 'password', label: 'Password', type: 'password', req: true })}
      <div id="lerr"></div><div class="actions"><button class="btn contained" type="submit">Sign in</button></div></form></div>`;
    wireFields($app);
    document.getElementById('lf').addEventListener('submit', async e => {
      e.preventDefault(); const f = new FormData(e.target);
      try { await api('/api/login', { username: f.get('username'), password: f.get('password') }); location.assign(BASE + '/investigation'); } // a fresh page: the tool list depends on who signed in
      catch (err) { document.getElementById('lerr').innerHTML = `<div class="alert error" style="margin-bottom:14px"><span class="ai">${ico.err}</span><div>${esc(err.message)}</div></div>`; }
    });
  }

  
  function field(f, value) {
    const v = value ?? f.default ?? '';
    const id = 'f-' + f.k; const lbl = esc(f.label) + (f.req ? ' *' : '');
    if (f.type === 'check') return `<label class="check" data-k="${f.k}"><input type="checkbox" name="${f.k}" ${v === 'true' ? 'checked' : ''}> ${esc(f.label)}</label>`;
    let input;
    if (f.type === 'select') input = `<select id="${id}" name="${f.k}">${f.options.map(([val, t]) => `<option value="${esc(val)}" ${String(v) === val ? 'selected' : ''}>${esc(t)}</option>`).join('')}</select><span class="caret">${ico.caret}</span>`;
    else if (f.type === 'textarea' || f.type === 'ids') input = `<textarea id="${id}" name="${f.k}" rows="${f.type === 'ids' ? 3 : 4}">${esc(v)}</textarea>`;
    else input = `<input id="${id}" name="${f.k}" type="${f.type === 'number' ? 'text' : f.type === 'date' ? 'date' : f.type === 'password' ? 'password' : 'text'}" ${f.type === 'number' ? 'inputmode="numeric"' : ''} value="${esc(v)}" autocomplete="off">`;
    return `<div class="field ${f.type === 'select' || f.type === 'date' ? 'select' : ''} ${String(v) ? 'filled' : ''}" data-k="${f.k}"><div class="box">${input}<label for="${id}">${lbl}</label></div>${f.help ? `<div class="help">${esc(f.help)}</div>` : ''}</div>`;
  }
  function wireFields(root) {
    root.querySelectorAll('.field input, .field textarea').forEach(i => { const up = () => i.closest('.field').classList.toggle('filled', !!i.value); i.addEventListener('input', up); i.addEventListener('change', up); });
  }

  // ---------- investigation ----------
  let lastResult = {};
  function explorer(selKey, filter) {
    const q = (filter || '').toLowerCase();
    const cats = CATS.map(c => ({ c, ops: c.ops.filter(o => !q || (o.title + ' ' + o.sub + ' ' + c.name).toLowerCase().includes(q)) })).filter(x => x.ops.length);
    const openCat = selKey ? OPS[selKey]?.cat.key : null;
    return cats.map(({ c, ops }) => {
      const open = q ? true : c.key === openCat || (window.__openCats || {})[c.key];
      return `<div class="cat ${c.last ? 'last' : ''}" data-cat="${c.key}"><div class="cat-h"><span class="emo">${c.emo}</span>${esc(c.name)}<span class="chev">${open ? ico.up : ico.down}</span></div>
        <div class="cat-ops" ${open ? '' : 'hidden'}>${ops.map(o => `<a class="op ${o.key === selKey ? 'sel' : ''}" href="/investigation/${o.key}" data-link><b>${esc(o.title)}</b><span>${esc(o.sub)}</span></a>`).join('')}</div></div>`;
    }).join('') || `<div class="nores">No operations match "${esc(filter)}".</div>`;
  }
  function wireExplorer(selKey) {
    window.__openCats ||= {};
    const list = document.getElementById('oplist');
    list.addEventListener('click', e => { const hd = e.target.closest('.cat-h'); if (!hd) return; const cat = hd.parentElement; const box = cat.querySelector('.cat-ops'); box.hidden = !box.hidden; window.__openCats[cat.dataset.cat] = !box.hidden; hd.querySelector('.chev').innerHTML = box.hidden ? ico.down : ico.up; });
    const s = document.getElementById('opsearch'); s.addEventListener('input', () => { list.innerHTML = explorer(selKey, s.value); });
  }

  function renderInvestigation(key) {
    const op = key ? OPS[key] : null;
    if (key && !op) return go('/investigation');
    const left = `<section class="card explorer"><div class="search">${ico.search}<input id="opsearch" placeholder="Search..." autocomplete="off"></div><div class="ops-label">Operations</div><div id="oplist">${explorer(key)}</div></section>`;
    if (!op) {
      page('investigation', rail('investigation', 'ops'), left + `<div class="opcol"><section class="card ophead"><h1>Investigation</h1><div class="alert info"><span class="ai">${ico.info}</span><div>Pick an operation on the left. Operations that change data are recorded in the <a href="/administration" data-link>audit trail</a>.</div></div>
        <p class="desc">${CATS.reduce((n, c) => n + c.ops.length, 0)} operations in ${CATS.length} categories.</p></section></div>`);
      return wireExplorer(null);
    }
    document.title = op.title + ' - Safety Toolbox';
    const roles = op.roles.map((r, i) => `<span class="chip ${i > 0 && i === op.roles.length - 1 && op.roles.length > 2 ? 'g' : ''}">${esc(r)}</span>`).join('');
    const alertText = op.alert || (op.write ? 'This operation changes live production data. Every execution is recorded in the <b>audit trail</b> with your account.' : 'This operation reads <b>live</b> production data. Results reflect the site as of when you execute it.');
    page('investigation', rail('investigation', 'ops'), left + `<div class="opcol">
      <section class="card ophead"><h1>${esc(op.title)}</h1><div class="alert info"><span class="ai">${op.write ? ico.info : ico.hour}</span><div>${alertText}</div></div>
        <p class="desc">${esc(op.desc)}</p><div class="roles"><b>Allowed Roles</b><div class="chips">${roles}</div></div>
        <div class="foot">For questions or concerns with this operation reach out to the Toolbox admins. See the <a href="/training" data-link>Operations Guide</a> for more information.</div></section>
      <section class="card"><div class="tabs"><button data-tab="execute" class="on">Execute</button><button data-tab="results">Results</button><button data-tab="history">My History</button></div><div id="tabbody"></div></section></div>`);
    wireExplorer(key);
    const tabs = document.querySelectorAll('.tabs button');
    const show = t => { tabs.forEach(b => b.classList.toggle('on', b.dataset.tab === t)); ({ execute: showExecute, results: showResults, history: showHistory })[t](op); };
    tabs.forEach(b => b.addEventListener('click', () => show(b.dataset.tab)));
    op.__show = show; show('execute');
  }

  function formValues(form) { const v = {}; form.querySelectorAll('[name]').forEach(i => { v[i.name] = i.type === 'checkbox' ? String(i.checked) : i.value; }); return v; }
  function showExecute(op) {
    const body = document.getElementById('tabbody'); const saved = op.__values || {};
    body.innerHTML = `<div class="panel"><form class="form" id="opform">${op.fields.map(f => field(f, saved[f.k])).join('')}
      <div class="actions"><button type="button" class="btn text" id="reset">Reset</button><button type="submit" class="btn contained" id="exec">Execute</button></div></form></div>`;
    const form = document.getElementById('opform'); wireFields(form);
    const vis = () => { const v = formValues(form); op.fields.forEach(f => { if (f.show) { const el = form.querySelector(`[data-k="${f.k}"]`); if (el) el.style.display = f.show(v) ? '' : 'none'; } }); };
    form.addEventListener('change', vis); vis();
    document.getElementById('reset').addEventListener('click', () => { op.__values = {}; showExecute(op); });
    form.addEventListener('submit', async e => {
      e.preventDefault(); const v = formValues(form); op.__values = v;
      let bad = false; op.fields.forEach(f => { const el = form.querySelector(`[data-k="${f.k}"]`); const miss = f.req && !(v[f.k] || '').trim() && (!f.show || f.show(v)); el?.classList.toggle('err', miss); if (miss) bad = true; });
      if (bad) return;
      if (op.write && /moderate-user|asset-takedown|revoke-item|toolbox-access/.test(op.key) && !confirm(`Execute "${op.title}"? This changes live data.`)) return;
      const btn = document.getElementById('exec'); btn.disabled = true; btn.innerHTML = '<span class="spinner" style="width:16px;height:16px;border-width:2px"></span>';
      const payload = {}; op.fields.forEach(f => { if (!f.show || f.show(v)) payload[f.k] = v[f.k]; });
      try { lastResult[op.key] = await api('/api/ops/' + op.key, payload); }
      catch (err) { lastResult[op.key] = { status: 'error', message: err.message, columns: [], rows: [] }; }
      op.__show('results');
    });
  }

  function cell(col, val) {
    if (val === null || val === undefined || val === '') return '';
    if (typeof val === 'boolean') return `<span class="bool-${val ? 't' : 'f'}">${val ? 'true' : 'false'}</span>`;
    const link = (href, text) => `<a class="ext" href="${href}" target="_blank" rel="noopener">${esc(text)} ${ico.ext}</a>`;
    if (/^(userid|owner_id|member|from|to)$/.test(col) && /^\d+$/.test(val)) return link(`${MAIN}/users/${val}/profile`, val);
    if (col === 'item_id' && /^\d+$/.test(val)) return link(`${MAIN}/catalog/${val}`, val);
    if (col === 'bundle_id') return link(`${MAIN}/bundles/${val}`, val);
    if (col === 'badge_id') return link(`${MAIN}/badges/${val}`, val);
    if (col === 'group_id') return link(`${MAIN}/communities/${val}/group`, val);
    if (col === 'root_place') return link(`${MAIN}/games/${val}`, val);
    if (col === 'link') return link(MAIN + val, val);
    if (col === 'source_asset' && /^\d+$/.test(val)) return link(`https://www.roblox.com/catalog/${val}`, val);
    return esc(val);
  }
  function showResults(op) {
    const body = document.getElementById('tabbody'); const r = lastResult[op.key];
    if (!r) { body.innerHTML = `<div class="panel"><div class="empty">Execute the operation to see results here.</div></div>`; return; }
    const ok = r.status === 'success';
    const sorted = { col: -1, dir: 1 };
    const draw = () => {
      let rows = r.rows.slice();
      if (sorted.col >= 0) rows.sort((a, b) => { const x = a[sorted.col], y = b[sorted.col]; return (typeof x === 'number' && typeof y === 'number' ? x - y : String(x ?? '').localeCompare(String(y ?? ''))) * sorted.dir; });
      body.innerHTML = `<div class="panel results"><div class="alert ${ok ? 'success' : 'error'}"><span class="ai">${ok ? ico.ok : ico.err}</span><div><div class="at">${ok ? 'Success' : 'Error'}</div>${esc(r.message)}</div></div>
        ${r.columns.length ? `<div class="grid"><table><thead><tr>${r.columns.map((c, i) => `<th data-c="${i}" style="cursor:pointer"><span>${esc(c)} ${sorted.col === i ? (sorted.dir > 0 ? '↑' : '↓') : ''}</span></th>`).join('')}</tr></thead>
        <tbody>${rows.length ? rows.map(row => `<tr>${row.map((v, i) => `<td class="${typeof v === 'number' && !/id|serial|root_place|link/.test(r.columns[i]) ? 'num' : ''} ${typeof v === 'string' && v.length > 48 ? 'long' : ''}">${cell(r.columns[i], v)}</td>`).join('')}</tr>`).join('') : `<tr><td colspan="${r.columns.length}" class="empty">No rows</td></tr>`}</tbody></table></div>
        <div class="gridfoot">Total Rows: ${rows.length}</div>` : ''}</div>`;
      body.querySelectorAll('th[data-c]').forEach(th => th.addEventListener('click', () => { const c = +th.dataset.c; sorted.dir = sorted.col === c ? -sorted.dir : 1; sorted.col = c; draw(); }));
    };
    draw();
  }
  async function showHistory(op) {
    const body = document.getElementById('tabbody'); body.innerHTML = `<div class="panel"><div class="empty"><span class="spinner"></span></div></div>`;
    try {
      const { data } = await api('/api/history?op=' + encodeURIComponent(op.key));
      body.innerHTML = `<div class="panel results">${data.length ? `<div class="grid"><table><thead><tr><th><span>executed</span></th><th><span>target</span></th><th><span>details</span></th></tr></thead><tbody>${data.map(d => `<tr><td>${esc(fmtTime(d.createdAt))}</td><td>${esc(d.targetType)} ${esc(d.targetId)}</td><td>${esc(d.details)}</td></tr>`).join('')}</tbody></table></div><div class="gridfoot">Total Rows: ${data.length}</div>`
        : `<div class="empty">${op.write ? 'You haven\'t executed this operation yet.' : 'Read-only operations aren\'t recorded in your history.'}</div>`}</div>`;
    } catch (e) { body.innerHTML = `<div class="panel"><div class="alert error"><span class="ai">${ico.err}</span><div>${esc(e.message)}</div></div></div>`; }
  }

  // ---------- overview ----------
  async function renderOverview() {
    page('overview', rail('overview', 'dash'), `<div class="wide ov"><h2>Overview</h2><div id="ov"><span class="spinner"></span></div></div>`);
    try {
      const o = await api('/api/overview');
      const stat = (n, l, href) => `<div class="card stat ${href ? 'link' : ''}" ${href ? `data-href="${href}"` : ''}><div class="n">${Number(n).toLocaleString()}</div><div class="l">${l}</div></div>`;
      document.getElementById('ov').innerHTML = `<div class="stats">${stat(o.pendingReviews, 'Tickets waiting (Asset Review)', '/tickets/asset-review')}${stat(o.activeModerations, 'Active bans & terminations', '/investigation/moderation-history')}
        ${stat(o.users, `Accounts (${o.newUsers} new today)`, '/investigation/user-lookup')}${stat(o.items, 'Marketplace items', '/investigation/item-lookup')}${stat(o.bundles, 'Bundles', '/investigation/bundle-copy')}
        ${stat(o.takenDown, 'Items taken down', '/investigation/asset-restore')}${stat(o.experiences, 'Experiences', '/investigation/universe-status')}${stat(o.groups, 'Communities', '/investigation/group-lookup')}</div>
        <div class="card sect"><h3>Recent Toolbox activity</h3>${o.recent.length ? `<div class="grid"><table><thead><tr><th><span>time</span></th><th><span>agent</span></th><th><span>operation</span></th><th><span>target</span></th><th><span>details</span></th></tr></thead><tbody>
        ${o.recent.map(a => `<tr><td>${esc(fmtTime(a.createdAt))}</td><td>${esc(a.admin)}</td><td>${OPS[a.action] ? `<a href="/investigation/${a.action}" data-link>${esc(OPS[a.action].title)}</a>` : esc(a.action)}</td><td>${esc(a.targetType)} ${esc(a.targetId)}</td><td>${esc(a.details)}</td></tr>`).join('')}</tbody></table></div>` : '<div class="empty">No activity yet.</div>'}</div>`;
      document.querySelectorAll('[data-href]').forEach(s => s.addEventListener('click', () => go(s.dataset.href)));
    } catch (e) { document.getElementById('ov').innerHTML = `<div class="alert error"><span class="ai">${ico.err}</span><div>${esc(e.message)}</div></div>`; }
  }

  
  const LABELS = ['Profanity', 'Harassment', 'Spam', 'Scamming', 'Dating/Romantic', 'Sexual Content', 'Directing Off Platform', 'Discriminatory', 'Asking For PII', 'Giving PII', 'Impersonation', 'Encouraging Dangerous Behavior',
    'Extortion/Blackmail', 'Illegal/Regulated Content', 'Misusing Roblox Systems', 'Political Content', 'Real Life Tragedy', 'Terrorism/Extremism', 'Suicide/Self Harm', 'Child Endangerment', 'Real Life Threats', 'Cheat and Exploits',
    'IRL Dangerous Activities', 'Violent Content and Gore', 'Roblox Economy', 'IP Violation', 'Contests and Sweepstakes', 'Advertising', 'Off Platform Speech and Behavior', 'Threats or Abuse of Roblox Employees or Affiliates'];
  const KEYS = '1234567890qwertyuiopasdfghjklzxcvbnm';
  const HUES = ['#7cb342', '#5c6bc0', '#26a69a', '#ef5350', '#ab47bc', '#ec407a', '#8d6e63', '#42a5f5', '#66bb6a', '#ffa726', '#78909c', '#d4e157'];
  let tk = { list: [], i: 0, labels: new Set(), history: [], blur: true, noMore: false };
  async function renderUgc() {
    document.title = 'Asset Review - UGC - Safety Toolbox';
    $app.innerHTML = appbar('tickets') + `<div class="ticketbar"><h2>Asset Review - UGC Accessories</h2></div><div id="ugcbody" style="padding:116px 24px 24px"><div class="empty"><span class="spinner"></span></div></div>`;
    wireAppbar();
    const draw = async () => {
      const box = document.getElementById('ugcbody');
      try {
        const rows = (await api('/api/ugc')).data;
        if (!rows.length) { box.innerHTML = `<div class="card" style="padding:40px;text-align:center"><h2 style="font-weight:400;margin:0 0 8px">No tasks in this queue</h2><div style="color:var(--text-2)">Every UGC submission has been reviewed.</div></div>`; return; }
        box.innerHTML = rows.map(r => {
          const ids = (r.template && r.template.assetIds) || [];
          const tiles = ids.map(a => `<a href="${BASE}/api/ugc/${r.id}/asset/${a}" target="_blank" style="display:inline-block;margin:0 8px 8px 0"><img src="${BASE}/api/ugc/${r.id}/asset/${a}" alt="${a}" style="width:160px;height:160px;object-fit:contain;background:#f0f0f0;border:1px solid var(--line)" onerror="this.replaceWith(Object.assign(document.createElement('span'),{textContent:'Asset ${a}',style:'display:inline-flex;width:160px;height:160px;align-items:center;justify-content:center;background:#f0f0f0;border:1px solid #ddd;font-size:12px;color:#777'}))"></a>`).join('');
          return `<div class="card" style="padding:16px;margin-bottom:16px;background:#fff"><div style="display:flex;justify-content:space-between;align-items:center"><b style="font-size:17px;font-weight:500">#${r.id} ${esc(r.name)}</b><span style="color:var(--text-2)">${esc(r.assetType)} - ${r.method === 'Link' ? 'Roblox item ' + r.sourceAssetId : '.rbxm file'}</span></div>
            <div style="margin:6px 0 12px;color:var(--text-2)">By <a href="${MAIN}/users/${r.uploaderId}/profile" target="_blank">${esc(r.uploader)}</a> - ${esc(fmtTime(r.createdAt))}${r.description ? '<br>' + esc(r.description) : ''}</div>
            <div style="font-weight:500;margin-bottom:6px">Template</div><div>${tiles || '<span style="color:var(--text-3)">No texture or mesh references were found in this asset.</span>'}</div>
            <div style="margin-top:10px;display:flex;gap:8px">${r.method === 'File' ? `<a class="btn text" href="${BASE}/api/ugc/${r.id}/file">Download .rbxm</a>` : `<a class="btn text" href="https://www.roblox.com/catalog/${r.sourceAssetId}" target="_blank">View on Roblox</a>`}
              <span style="flex:1"></span><button class="btn text" data-d="reject" data-id="${r.id}" style="color:#d32f2f">Reject</button><button class="btn contained" data-d="approve" data-id="${r.id}">Approve</button></div></div>`;
        }).join('');
        box.querySelectorAll('[data-d]').forEach(b => b.onclick = async () => {
          const reject = b.dataset.d === 'reject'; const reason = reject ? (prompt('Reason for rejecting (shown to the creator):') || '') : '';
          if (reject && !reason) return;
          try { await api('/api/ugc/' + b.dataset.id, { decision: b.dataset.d, reason }); toast(`Submission #${b.dataset.id} ${reject ? 'rejected' : 'approved'}.`); draw(); } catch (e) { toast(e.message); }
        });
      } catch (e) { box.innerHTML = `<div class="alert error"><span class="ai">${ico.err}</span><div>${esc(e.message)}</div></div>`; }
    };
    draw();
  }
  async function renderTickets() {
    document.title = 'Asset Review - Safety Toolbox';
    $app.innerHTML = appbar('tickets') + `<div class="ticketbar"><h2>Asset Review - Community Images</h2><div class="right"><label class="check" style="margin:0"><input type="checkbox" id="nomore" ${tk.noMore ? 'checked' : ''}> No more tasks, please</label>
      <span>Blur <span class="toggle ${tk.blur ? 'on' : ''}" id="blur"></span></span></div></div><div id="tkbody" style="padding-top:116px"><div class="empty"><span class="spinner"></span></div></div>`;
    wireAppbar();
    document.getElementById('blur').addEventListener('click', e => { tk.blur = !tk.blur; e.target.classList.toggle('on', tk.blur); document.querySelector('.imgwrap img')?.classList.toggle('blur', tk.blur); });
    document.getElementById('nomore').addEventListener('change', e => { tk.noMore = e.target.checked; });
    try { tk.list = (await api('/api/tickets')).data; tk.i = 0; tk.labels = new Set(); drawTicket(); }
    catch (e) { document.getElementById('tkbody').innerHTML = `<div class="alert error" style="margin:20px"><span class="ai">${ico.err}</span><div>${esc(e.message)}</div></div>`; }
  }
  function drawTicket() {
    const body = document.getElementById('tkbody'); const t = tk.list[tk.i];
    if (!t) { body.innerHTML = `<div class="card" style="margin:24px;padding:40px;text-align:center"><h2 style="font-weight:400;margin:0 0 8px">No tasks in this queue</h2><div style="color:var(--text-2)">Every community image has been reviewed. New uploads appear here automatically.</div><div style="margin-top:18px"><button class="btn outlined" id="refresh">Refresh</button></div></div>`; document.getElementById('refresh').onclick = renderTickets; return; }
    const initials = me.name.slice(0, 2).toUpperCase();
    body.innerHTML = `<div style="display:grid;grid-template-columns:1fr 360px;min-height:calc(100vh - 116px);background:#fff">
      <div style="border-right:1px solid var(--line)">
        <div style="display:flex;align-items:center;gap:14px;padding:10px 14px;border-bottom:1px solid var(--line)"><b style="font-weight:500">#${tk.i}</b>
          <span style="display:flex;align-items:center;gap:8px;font-size:12.5px;color:var(--text-2)"><span style="width:30px;height:30px;border-radius:50%;background:#e0e0e0;display:flex;align-items:center;justify-content:center;font-size:12px;color:#555;overflow:hidden"><img src="${BASE}/api/headshot" alt="" style="width:100%;height:100%;object-fit:cover" onerror="this.replaceWith(document.createTextNode(this.dataset.i))" data-i="${esc(initials)}"></span><span><span style="color:var(--text)">${esc(me.name)}</span><br>claimed, just now</span></span>
          <span style="margin-left:6px;color:var(--text-3)">${ico.caret}</span><span style="width:24px"></span>
          <button class="btn text" id="t-undo" title="Undo" style="padding:4px;color:#424242">${ico.undo}</button><button class="btn text" title="Redo" style="padding:4px;color:#bdbdbd" disabled>${ico.redo}</button>
          <button class="btn text" id="t-clear" title="Clear labels" style="padding:4px;color:#d32f2f">${ico.x}</button><button class="btn text" id="t-skip" title="Skip task" style="padding:4px;color:#424242">${ico.swap}</button></div>
        <div style="padding:14px 14px 8px"><div style="font-size:17px;font-weight:500;margin-bottom:8px">Content Type: image/community-${esc(t.kind.toLowerCase())}</div>
          <div class="imgwrap"><img src="${BASE}/api/tickets/${t.id}/image" class="${tk.blur ? 'blur' : ''}" alt="Uploaded image"></div>
          <div style="display:flex;flex-wrap:wrap;gap:6px 6px" id="labels">${LABELS.map((l, i) => `<span class="lbl" data-l="${esc(l)}" style="cursor:pointer;display:inline-flex;align-items:center;gap:8px;padding:3px 9px;font-size:13px;border-left:4px solid ${HUES[i % HUES.length]};background:${tk.labels.has(l) ? HUES[i % HUES.length] + '33' : '#f5f5f5'};border-radius:2px">${esc(l)}<span style="color:var(--text-3);font-size:11px">${KEYS[i] || ''}</span></span>`).join('')}</div></div>
        <div style="padding:10px 14px;color:var(--text-3);font-size:12.5px;border-top:1px solid var(--line-soft);margin-top:14px">Task #${t.id}</div></div>
      <div><button class="btn contained" id="submit" style="width:100%;border-radius:0;padding:13px;font-size:15px;text-transform:none;letter-spacing:0">Submit</button>
        <div style="padding:14px 12px;display:flex;justify-content:space-between;border-bottom:1px solid var(--line-soft)"><span style="font-weight:500">Annotation History</span><span style="color:var(--text-3)">#${t.id}</span></div>
        <div style="padding:12px;color:var(--text-2);border-bottom:1px solid var(--line-soft)">${tk.labels.size ? `${tk.labels.size} label(s) selected: the image will be <b style="color:#d32f2f">rejected</b>` : 'No labels selected: the image will be <b style="color:#2e7d32">approved</b>'}</div>
        <div style="padding:10px 12px"><div style="display:flex;background:#f5f5f5;border-radius:4px;padding:3px;font-size:12.5px;margin-bottom:10px"><span style="flex:1;text-align:center;background:#fff;border-radius:3px;padding:3px">Labels ${tk.labels.size}</span><span style="flex:1;text-align:center;padding:3px;color:var(--text-3)">Details</span></div>
          ${[...tk.labels].map((l, i) => `<div style="display:flex;align-items:center;gap:8px;padding:6px 4px 6px 18px;font-size:13px;color:#2e7d32">${i + 1}&nbsp; AbuseType_${esc(l.replace(/[^A-Za-z]/g, ''))} <span style="margin-left:auto;color:var(--text-3)">${ico.eye}</span></div>`).join('') || '<div style="color:var(--text-3);font-size:13px;padding:4px">No labels yet</div>'}</div>
        <div style="padding:12px;border-top:1px solid var(--line-soft)"><div style="font-weight:500;margin-bottom:8px">Ticket Information</div><div class="kv" style="padding:0;grid-template-columns:110px 1fr">
          <span class="k">Ticket ID</span><span>${t.id}</span><span class="k">Created At</span><span>${esc(fmtTime(t.createdAt))}</span><span class="k">Queue</span><span>/abuse.image/community/en_us</span>
          <span class="k">Community</span><span><a href="${MAIN}/communities/${t.groupId}/group" target="_blank">${esc(t.group)}</a></span><span class="k">Uploader</span><span><a href="${MAIN}/users/${t.uploaderId}/profile" target="_blank">${esc(t.uploader)}</a></span>
          <span class="k">Image</span><span>${esc(t.kind)}, ${t.width}×${t.height}</span><span class="k">In queue</span><span>${tk.list.length} task(s)</span></div></div></div></div>`;
    body.querySelectorAll('.lbl').forEach(el => el.addEventListener('click', () => toggleLabel(el.dataset.l)));
    document.getElementById('t-clear').onclick = () => { tk.history.push(new Set(tk.labels)); tk.labels.clear(); drawTicket(); };
    document.getElementById('t-undo').onclick = () => { if (tk.history.length) { tk.labels = tk.history.pop(); drawTicket(); } };
    document.getElementById('t-skip').onclick = () => { tk.i = (tk.i + 1) % tk.list.length; tk.labels = new Set(); tk.history = []; drawTicket(); };
    document.getElementById('submit').onclick = submitTicket;
  }
  function toggleLabel(l) { tk.history.push(new Set(tk.labels)); tk.labels.has(l) ? tk.labels.delete(l) : tk.labels.add(l); drawTicket(); }
  async function submitTicket() {
    const t = tk.list[tk.i]; if (!t) return;
    try {
      await api('/api/tickets/' + t.id, { decision: tk.labels.size ? 'reject' : 'approve', labels: [...tk.labels] });
      toast(`Task #${t.id} ${tk.labels.size ? 'rejected' : 'approved'}.`);
      tk.list.splice(tk.i, 1); if (tk.i >= tk.list.length) tk.i = 0; tk.labels = new Set(); tk.history = [];
      if (tk.noMore) return go('/overview');
      drawTicket();
    } catch (e) { toast(e.message); }
  }
  document.addEventListener('keydown', e => {
    if (!location.pathname.startsWith('/tickets') || e.target.closest('input, textarea, select') || e.metaKey || e.ctrlKey || e.altKey) return;
    if (e.key === 'Enter') { e.preventDefault(); submitTicket(); return; }
    const i = KEYS.indexOf(e.key.toLowerCase()); if (i >= 0 && i < LABELS.length) toggleLabel(LABELS[i]);
  });

  // ---------- administration ----------
  function renderAdmin(view) {
    const map = { audit: 'audit-log', access: 'toolbox-access' };
    if (view === 'queues') {
      page('administration', rail('administration', 'queues'), `<div class="opcol"><section class="card ophead"><h1>Queue Control</h1><div class="alert info"><span class="ai">${ico.info}</span><div>Queues are worked from <b>Tickets</b>. A ticket is created for every community image upload and closes when an agent submits a decision.</div></div>
        <div class="grid" style="margin-top:20px"><table><thead><tr><th><span>queue</span></th><th><span>content</span></th><th><span>route</span></th><th><span>open tasks</span></th></tr></thead><tbody><tr><td><a href="/tickets/asset-review" data-link>Asset Review - Community Images</a></td><td>image/community-emblem, image/community-cover</td><td>/abuse.image/community/en_us</td><td id="qn"><span class="spinner" style="width:14px;height:14px;border-width:2px"></span></td></tr></tbody></table></div></section></div>`);
      api('/api/tickets').then(r => { document.getElementById('qn').textContent = r.data.length; }).catch(() => {});
      return;
    }
    const op = OPS[map[view]];
    if (!op) { page('administration', rail('administration', view), '<div class="card wide" style="padding:28px">Only administrators can use this page.</div>'); return; }
    document.title = op.title + ' - Safety Toolbox';
    page('administration', rail('administration', view), `<div class="opcol"><section class="card ophead"><h1>${esc(op.title)}</h1><div class="alert info"><span class="ai">${ico.info}</span><div>${view === 'audit' ? 'If it\'s not in the audit, it didn\'t happen. Every operation that changes data is recorded here with the agent who ran it.' : 'Each agent can run the tools of their departments; administrators can run everything. Removing access signs the account out of the Toolbox immediately.'}</div></div>
      <p class="desc">${esc(op.desc)}</p></section><section class="card"><div class="tabs"><button data-tab="execute" class="on">${view === 'audit' ? 'Search' : 'Execute'}</button><button data-tab="results">Results</button><button data-tab="history">My History</button></div><div id="tabbody"></div></section></div>`);
    const tabs = document.querySelectorAll('.tabs button');
    const show = t => { tabs.forEach(b => b.classList.toggle('on', b.dataset.tab === t)); ({ execute: showExecute, results: showResults, history: showHistory })[t](op); };
    tabs.forEach(b => b.addEventListener('click', () => show(b.dataset.tab)));
    op.__show = show;
    if (view === 'audit' && !lastResult[op.key]) api('/api/ops/audit-log', {}).then(r => { lastResult[op.key] = r; show('results'); }).catch(() => show('execute')); else show('execute');
  }

  // ---------- training ----------
  function renderTraining() {
    page('training', rail('training', 'guide'), `<div class="card wide training"><h2>Operations Guide</h2><div style="color:var(--text-2)">What every Safety Toolbox operation does. Operations marked <span class="chip">writes</span> change live data and are audited.</div>
      ${CATS.map(c => `<h3><span style="font-size:22px">${c.emo}</span>${esc(c.name)}</h3>${c.ops.map(o => `<div class="op-doc"><b><a href="/investigation/${o.key}" data-link>${esc(o.title)}</a></b> ${o.write ? '<span class="chip">writes</span>' : '<span class="chip g">read only</span>'}<div>${esc(o.desc)}</div></div>`).join('')}`).join('')}
      <h3><span style="font-size:22px">🎫</span>Tickets</h3><div class="op-doc"><b><a href="/tickets/asset-review" data-link>Asset Review - Community Images</a></b><div>Review uploaded community emblems and cover photos. Pick every abuse label that applies (hotkeys shown on each label) and submit: an image with no labels is approved, an image with any label is rejected. Enter submits; the swap button skips a task.</div></div></div>`);
  }

  render();
})();
