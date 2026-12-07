<script>
	import { page } from '$app/state';
	import { base } from '$app/paths';
	import { count, dateTime } from '$lib/api.js';
	import { resource } from '$lib/experience.svelte.js';

	const r = resource('places', 'Publish settings');
	let files = $state();
	let name = $state('');
	const query = () => (r.data.placeId === r.data.rootPlaceId ? '' : `?placeId=${r.data.placeId}`);

	async function publish(event) {
		event.preventDefault();
		const form = new FormData();
		form.set('file', files[0]);
		if (await r.send(`places${query()}`, { method: 'POST', body: form })) event.target.reset();
	}
	async function add(event) {
		event.preventDefault();
		if (await r.send('subplaces', { method: 'POST', body: { name } })) name = '';
	}
	function remove() {
		if (confirm('Remove this place? Its servers shut down and its ID stops working.')) r.send(`subplaces/${r.data.placeId}`, { method: 'DELETE' });
	}
</script>

<div class="content">
	{#if r.error}<p class="error">{r.error}</p>{/if}
	{#if r.data}
		<h3>Places</h3>
		<div class="pills">
			{#each r.data.places as p (p.placeId)}
				<button class="pill" class:on={p.placeId === r.data.placeId} onclick={() => r.send(`places?placeId=${p.placeId}`)}>{p.name}{p.root ? ' (start place)' : ''}</button>
			{/each}
		</div>
		<form class="line" onsubmit={add}>
			<input aria-label="New place name" placeholder="New place name" bind:value={name} maxlength="50" required />
			<button class="btn" disabled={r.busy}>Add place</button>
		</form>
		<p class="muted">Place ID {r.data.placeId} · <a class="link" href="/games/{r.data.placeId}" data-sveltekit-reload>View on site</a></p>
		{#if r.data.placeId !== r.data.rootPlaceId}
			<p class="muted">Teleporting between places from inside a game isn't supported by the game server yet.</p>
			<button class="btn danger" disabled={r.busy} onclick={remove}>Remove place</button>
		{/if}
			<form class="panel" onsubmit={publish}>
				<label>Publish a new version (.rbxl or .rbxlx)<input type="file" accept=".rbxl,.rbxlx" bind:files required /></label>
				<button class="btn primary large" disabled={r.busy || !files?.length}>{r.busy ? 'Working…' : 'Publish'}</button>
				<p class="muted">A server starts when someone joins and stops a few minutes after the last player leaves.</p>
			</form>
			<h3>Version history</h3>
			<div class="table-wrap">
				<table>
					<thead><tr><th>Version</th><th>Published by</th><th>Date</th><th>Size</th><th></th></tr></thead>
					<tbody>
						{#each r.data.versions as v (v.number)}
							<tr>
								<td>v{v.number}{v.number === r.data.published ? ' (live)' : ''}</td>
								<td>{v.creator}</td>
								<td>{dateTime(v.created)}</td>
								<td>{count(Math.ceil(v.bytes / 1024))} KB</td>
								<td>
									<a class="link" href="{base}/api/experiences/{page.params.id}/places/{v.number}/file{query()}" data-sveltekit-reload>Download</a>
									{#if v.number !== r.data.published}<button class="btn" disabled={r.busy} onclick={() => r.send(`places/${v.number}/publish${query()}`, { method: 'POST' })}>Restore</button>{/if}
								</td>
							</tr>
						{/each}
					</tbody>
				</table>
			</div>
			{#if !r.data.versions.length}<div class="empty"><p class="muted">Nothing published yet.</p></div>{/if}
		<h3>Private servers</h3>
		<label class="check"><input type="checkbox" checked={r.data.privateServers} disabled={r.busy} onchange={(e) => r.send('private-servers', { method: 'PUT', body: { enabled: e.currentTarget.checked } })} /> Let players make free private servers</label>
	{:else if !r.error}<p class="muted">Loading…</p>{/if}
</div>

<style>
	h3 { margin: 24px 0 8px; }
	.panel { display: flex; flex-direction: column; gap: 12px; align-items: flex-start; border: 1px solid var(--line); border-radius: 12px; padding: 20px; max-width: 640px; margin-top: 12px; }
	.line { display: flex; gap: 8px; margin: 12px 0; flex-wrap: wrap; }
	.check { flex-direction: row; align-items: center; }
	.check input { min-height: 0; }
	td .btn { margin-left: 12px; }
</style>
