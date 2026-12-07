# Discord lookup command and webhook

`GET /v1/discord/bot/lookup?username=<name>` (or `userId=<id>`) answers with a profile summary and a ready-made Discord `embed`
(name, badges, friends/followers/following, status, profile status, inventory, joined, groups, avatar). It uses the same bearer
secret as the other `/v1/discord/bot/*` routes: `Authorization: Bearer <Discord__BotApiSecret>`. Only what the public profile
shows is returned. Add `&webhook=1` and the API also posts the embed to the lookup channel's webhook.

## Webhook (channel 1578095825358159883)

In that channel: Edit Channel > Integrations > Webhooks > New Webhook > Copy Webhook URL. Put it on the host as the secret
`Discord__WebhookUrl` (never commit it). Only `https://discord.com/api/webhooks/...` URLs are accepted.

## Badge emojis (matched by name)

Upload the four PNGs in `assets/discord-emoji/` to the Discord server under exactly these names: `ryzon_plus`, `ryzon_booster_plus`,
`ryzon_verified`, `ryzon_staff`. Nothing else to configure: the embed uses them by name.

* The bot swaps the `:ryzon_plus:` style tokens in the embed for its server's emoji (snippet below).
* For the webhook (and so the API itself can fill them in), give the API the bot token as `Discord__BotToken` (or `DISCORD_BOT_TOKEN`); it reads the
  server's emojis by name and caches them for 10 minutes. Without it the webhook shows each badge's name in bold instead.
* `Discord__Emoji__Plus` / `BoosterPlus` / `Verified` / `Staff` still override one badge with a fixed `<:name:id>`.

## Bot command (discord.js, in the bot's repo)

```js
// ,lookup <username>   or   /lookup username:<name>
const res = await fetch(`${process.env.RYZON_API}/v1/discord/bot/lookup?username=${encodeURIComponent(name)}`, {
  headers: { Authorization: `Bearer ${process.env.RYZON_BOT_API_SECRET}` },
});
if (res.status === 404) return reply('No Ryzon user with that name.');
if (!res.ok) return reply('Lookup failed.');
const { embed } = await res.json();
// ":ryzon_plus:" -> the server's emoji of that name (left as its name if the emoji is missing)
const swap = (t) => t.replace(/:(ryzon_[a-z_]+):/g, (m, n) => { const e = guild.emojis.cache.find((x) => x.name === n); return e ? e.toString() : m; });
embed.title = swap(embed.title);
return reply({ embeds: [embed] });
```

`RYZON_API` is the site address the bot already uses for `/v1/discord/bot/verify`.

## The bot only has `lookup`

The bot's login-code command is gone (`POST /v1/discord/bot/login-code` was removed); quick login is approved on the website
(auth-token-service `entercode` / `validateCode`). Codes by Discord DM are sent only by the website, never by a bot command:

* `POST /v1/discord/dm-code/send` `{ "purpose": "two-step" | "passwordless" }` (signed in): DMs a six-digit code to the Discord account
  linked to that user (needs `Discord__BotToken`). Codes live ten minutes, one resend per minute, five per hour.
* `POST /v1/discord/dm-code/verify` `{ "purpose": ..., "code": "123456" }` (signed in): `{ "verified": true }` once, five tries.

The 2FA form and the "tired of passwords" prompt call these two routes. `/v1/discord/bot/verify` and `/accounts` stay: they are the bot's
background sync of server membership and boosters, not commands.
