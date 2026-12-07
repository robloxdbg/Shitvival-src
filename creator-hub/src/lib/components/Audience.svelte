<script>
	import { count, dateTime } from '$lib/api.js';
	import { resource } from '$lib/experience.svelte.js';

	let { title } = $props();
	const r = resource('audience', title);
	const time = (s) => (s >= 3600 ? `${(s / 3600).toFixed(1)} h` : `${Math.round(s / 60)} min`);
</script>

<div class="content">
	{#if r.error}<p class="error">{r.error}</p>{/if}
	{#if r.data}
		{@const d = r.data}
		<div class="stats">
			{#each [['Players', count(d.players)], ['Average play time', time(d.averageSeconds)], ['Favorites', count(d.favorites)], ['Followers', count(d.followers)], ['Likes', count(d.upVotes)], ['Dislikes', count(d.downVotes)]] as [label, value] (label)}
				<div><span class="muted">{label}</span><h2>{value}</h2></div>
			{/each}
		</div>
		<h3>Recent players</h3>
		<div class="table-wrap">
			<table>
				<thead><tr><th>Player</th><th>Last played</th><th>Total time</th></tr></thead>
				<tbody>
					{#each d.recent as p (p.id)}<tr><td><a class="link" href="/users/{p.id}/profile" data-sveltekit-reload>{p.name}</a></td><td>{dateTime(p.lastPlayed)}</td><td>{time(p.seconds)}</td></tr>{/each}
				</tbody>
			</table>
		</div>
		{#if !d.recent.length}<div class="empty"><p class="muted">Nobody has played yet.</p></div>{/if}
	{:else if !r.error}<p class="muted">Loading…</p>{/if}
</div>

<style>
	.stats { display: grid; grid-template-columns: repeat(auto-fill, minmax(170px, 1fr)); gap: 16px; margin-bottom: 32px; }
	.stats div { border: 1px solid var(--line); border-radius: 12px; padding: 16px; }
	h3 { margin-bottom: 12px; }
</style>
