<script>
	import { dateTime } from '$lib/api.js';
	import { resource } from '$lib/experience.svelte.js';

	const r = resource('bans', 'Moderation');
	let username = $state('');
	let reason = $state('');
	let days = $state(0);

	async function ban(event) {
		event.preventDefault();
		if (await r.send('bans', { method: 'POST', body: { username, reason, days } })) username = reason = '';
	}
</script>

<div class="content">
	<h3>Bans</h3>
	<p class="muted">A banned user can't join. Someone already in a server stays until they leave.</p>
	<form onsubmit={ban}>
		<label>Username<input bind:value={username} maxlength="20" required /></label>
		<label>Length<select bind:value={days}><option value={0}>Permanent</option><option value={1}>1 day</option><option value={7}>7 days</option><option value={30}>30 days</option></select></label>
		<label>Reason<input bind:value={reason} maxlength="400" /></label>
		<button class="btn primary large" disabled={r.busy}>Ban</button>
	</form>
	{#if r.error}<p class="error">{r.error}</p>{/if}
	{#if r.data}
		<div class="table-wrap">
			<table>
				<thead><tr><th>User</th><th>Reason</th><th>Since</th><th>Until</th><th></th></tr></thead>
				<tbody>
					{#each r.data.items as b (b.userId)}
						<tr><td>{b.name}</td><td>{b.reason}</td><td>{dateTime(b.created)}</td><td>{b.expires ? dateTime(b.expires) : 'Permanent'}</td><td><button class="btn" onclick={() => r.send(`bans/${b.userId}`, { method: 'DELETE' })}>Unban</button></td></tr>
					{/each}
				</tbody>
			</table>
		</div>
		{#if !r.data.items.length}<div class="empty"><p class="muted">Nobody is banned.</p></div>{/if}
	{/if}
</div>

<style>
	form { display: flex; gap: 12px; flex-wrap: wrap; align-items: flex-end; margin: 16px 0; }
</style>
