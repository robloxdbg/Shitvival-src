<script>
	import { base } from '$app/paths';
	import { api, thumbnails, count, date } from '$lib/api.js';
	import { hub } from '$lib/state.svelte.js';
	import { art } from '$lib/media.js';

	hub.crumbs = [{ label: 'Analytics' }];
	let pictures = $state({});
	const load = api('projects').then(async ({ projects }) => {
		thumbnails('games', projects.map((p) => p.id)).then((t) => (pictures = t));
		return Promise.all(projects.map(async (p) => ({ ...p, data: await api(`analytics/${p.id}?days=7`) })));
	});
	const sum = (values) => values.reduce((a, b) => a + b, 0);
</script>

<div class="content">
	<p class="muted">Data from {date(Date.now() - 6 * 864e5)} to {date(Date.now())}</p>
	<img class="watch" src={art.watchlist} alt="" />
	<h3>{hub.user.displayName}'s Experiences</h3>
	{#await load}
		<p class="muted">Loading…</p>
	{:then rows}
		<div class="table-wrap">
			<table>
				<thead><tr><th>Experience</th><th>Players today</th><th>Players (7 days)</th><th>New likes (7 days)</th><th>Total visits</th></tr></thead>
				<tbody>
					{#each rows as p (p.id)}
						<tr>
							<td>
								<a class="exp" href="{base}/dashboard/creations/experiences/{p.id}/analytics">
									{#if pictures[p.id]}<img src={pictures[p.id]} alt="" />{:else}<span></span>{/if}
									<b class="link">{p.name}</b>
								</a>
							</td>
							<td>{p.data.players.at(-1)}</td>
							<td>{sum(p.data.players)}</td>
							<td>{sum(p.data.likes)}</td>
							<td>{count(p.visits)}</td>
						</tr>
					{/each}
				</tbody>
			</table>
		</div>
		{#if !rows.length}<div class="empty"><p class="muted">Create an experience to see its numbers.</p></div>{/if}
	{:catch e}
		<p class="error">{e.message}</p>
	{/await}
</div>

<style>
	.watch { display: block; width: min(720px, 100%); margin-top: 24px; border-radius: 12px; }
	h3 { margin: 32px 0 16px; }
	.exp { display: flex; align-items: center; gap: 12px; }
	.exp img, .exp span { width: 40px; height: 40px; border-radius: 8px; background: var(--surface-2); }
</style>
