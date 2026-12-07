<script>
	import { page } from '$app/state';
	import { api } from '$lib/api.js';
	import { hub } from '$lib/state.svelte.js';
	import Chart from '$lib/components/Chart.svelte';

	let days = $state(14);
	let data = $state(null);
	let error = $state('');
	$effect(() => {
		api(`projects/${page.params.id}`)
			.then((p) => (hub.crumbs = [{ label: 'Creations', href: '/dashboard/creations' }, { label: p.name, href: `/dashboard/creations/experiences/${p.id}/overview` }, { label: 'Analytics' }]))
			.catch((e) => (error = e.message));
	});
	$effect(() => {
		data = null;
		api(`analytics/${page.params.id}?days=${days}`).then((r) => (data = r)).catch((e) => (error = e.message));
	});
</script>

<div class="content">
	<select bind:value={days} aria-label="Date range">
		{#each [7, 14, 28, 60] as d (d)}<option value={d}>Last {d} days</option>{/each}
	</select>
	{#if error}
		<p class="error">{error}</p>
	{:else if data}
		{#each [['players', 'Players by day of their latest session'], ['likes', 'Likes received per day']] as [key, title] (key)}
			<section>
				<h3>{title}</h3>
				<p class="muted">Total {data[key].reduce((a, b) => a + b, 0)}</p>
				<Chart labels={data.labels} values={data[key]} />
			</section>
		{/each}
	{:else}
		<p class="muted">Loading…</p>
	{/if}
</div>

<style>
	section { border: 1px solid var(--line); border-radius: 12px; padding: 24px; margin-top: 16px; display: flex; flex-direction: column; gap: 4px; }
</style>
