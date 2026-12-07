# Ryzon rewards, Plus and Discord

Daily rewards on `/upgrades/robux` pay 30, 45, 60, 75, 90, 120 and 180 Ryzon currency. No ads or real-money payment is required. One claim is allowed per UTC day; missing a day resets the seven-day cycle. Claims lock the account row and save balance changes and ledger entries in the same PostgreSQL transaction.

There are two public Plus tiers: Ryzon Plus pays 150 per month after joining/linking Discord; Booster Plus pays 2,000 per month to verified boosters and discounts primary catalog purchases by 10%. An upgrade within a monthly period pays only the difference, so the maximum monthly payout is 2,000. Monthly claims are manual on `/plus`; daily claims remain on `/upgrades/robux`. Membership and boost verification must be less than five minutes old. Legacy memberships migrate to the regular tier with automatic renewal disabled. Existing administrative grants remain available to operators.

The existing Roblox subscription cards, benefit renderer and SimpleModal component are reused. Daily rewards are a Ryzon-specific component matching the supplied reference. The five-second affiliation notice appears on login/signup once per browser tab session. This notice is informational, not authentication.

Server: `1363553262682378422`; invite: https://discord.gg/qJT2P7JsNg.

Bot source is maintained on the `ryzon-bot` branch. Configure `Discord__BotApiSecret` on the website and the matching `RYZON_BOT_API_SECRET` on the bot, using a random secret of at least 32 characters. Configure `DISCORD_BOT_TOKEN` on the bot. Never commit these values.

To enable the optional Discord OAuth login, configure `Discord__ClientId`, `Discord__ClientSecret` and `Discord__RedirectUri=https://ryzon.wtf/auth/discord/callback`. Register that exact callback URI with Discord. OAuth uses `identify` and `guilds.members.read`, verifies state with an encrypted HttpOnly cookie, and does not store access tokens. Discord login requires an existing linked Ryzon account; it does not silently create accounts. Bot linking uses a one-use code that expires in ten minutes. Discord identities can link to only one Ryzon account.

Apply the new EF migrations before running the new binary, or enable `Database__MigrateOnStartup`. Existing navbar, sidebar, catalog and marketplace controls remain the captured clients. The notification bell uses the current Sendr `Default` visual-item response for social/economy notifications and the captured private-message response for inbox alerts. Private messages respect recipient privacy and blocks; chat requires friendships and filters configured blocked terms.
