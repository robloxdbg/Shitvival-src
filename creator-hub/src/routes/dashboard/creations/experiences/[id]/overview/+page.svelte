<script>
	import { page } from '$app/state';
	import { base } from '$app/paths';
	import { api, thumbnails, count, dateTime } from '$lib/api.js';
	import { hub } from '$lib/state.svelte.js';
	import Icon from '$lib/components/Icon.svelte';
	import Chart from '$lib/components/Chart.svelte';

	let project = $state(null);
	let picture = $state('');
	let data = $state(null);
	let metric = $state('players');
	let days = $state(7);
	let error = $state('');
	let copied = $state(false);
	let id = $derived(page.params.id);

	$effect(() => {
		const wanted = id;
		project = null;
		error = '';
		api(`projects/${wanted}`)
			.then((p) => {
				project = p;
				hub.crumbs = [{ label: 'Creations', href: '/dashboard/creations' }, { label: p.name }, { label: 'Overview' }];
			})
			.catch((e) => (error = e.message));
		thumbnails('games', [wanted]).then((t) => (picture = t[wanted] ?? ''));
	});
	$effect(() => {
		data = null;
		api(`analytics/${id}?days=${days}`).then((r) => (data = r)).catch((e) => (error = e.message));
	});

	async function copy() {
		await navigator.clipboard.writeText(`${location.origin}/games/${project.placeId}`);
		copied = true;
	}
	const total = (key) => (data ? data[key].reduce((a, b) => a + b, 0) : '--');
</script>

<div class="content">
	{#if error}<p class="error">{error}</p>{/if}
	{#if project}
		<div class="hero">
			{#if picture}<img src={picture} alt="" />{:else}<span class="ph"></span>{/if}
			<div>
				<h2>{project.name}</h2>
				<p class="muted">Game access: <a class="under" href="{base}/dashboard/creations/experiences/{id}/configure">{project.visibility === 'public' ? 'Public' : 'Private'}</a></p>
				<p class="muted">Updated {dateTime(project.updatedAt)}</p>
				<p class="muted counts">
					<span><Icon name="regular-thumb-up" size={16} /> {count(project.likes)}</span>
					<span>{count(project.visits)} Visits</span>
				</p>
				<div class="buttons">
					<button class="btn primary" disabled title="Studio publishing isn't available yet">Edit in Studio</button>
					<a class="btn" href="/games/{project.placeId}" data-sveltekit-reload>View on site</a>
				</div>
			</div>
		</div>

		<h3>Get Started</h3>
		<p class="muted">Use these tips to get more players and activate insights.</p>
		<div class="tips">
			<div class="tip">
				<div class="tip-head"><span><Icon name="share" size={16} /></span><b>Invite users to play</b></div>
				<p class="muted">Share your experience with friends and on social media.</p>
				<button class="action" onclick={copy}>{copied ? 'Copied' : 'Copy link'}</button>
			</div>
			<div class="tip">
				<div class="tip-head"><span><Icon name="refresh" size={16} /></span><b>Check your numbers</b></div>
				<p class="muted">See who played and who liked your experience.</p>
				<a class="action" href="{base}/dashboard/creations/experiences/{id}/analytics">Open analytics</a>
			</div>
			<div class="tip">
				<div class="tip-head"><span><Icon name="rocket" size={16} /></span><b>Make regular updates</b></div>
				<p class="muted">Keep your name and description fresh. Keep going!</p>
				<a class="action" href="{base}/dashboard/creations/experiences/{id}/configure">Configure</a>
			</div>
		</div>

		<section class="snapshot">
			<div class="snapshot-head">
				<h3>Snapshot</h3>
				<select bind:value={days} aria-label="Date range">
					{#each [7, 14, 28] as d (d)}<option value={d}>Last {d} days</option>{/each}
				</select>
			</div>
			<div class="metrics">
				{#each [['players', 'Players'], ['likes', 'New likes']] as [key, label] (key)}
					<button class:on={metric === key} onclick={() => (metric = key)}>{label}<b>{total(key)}</b></button>
				{/each}
			</div>
			{#if data}<Chart labels={data.labels} values={data[metric]} />{/if}
		</section>
	{:else if !error}
		<p class="muted">Loading…</p>
	{/if}
</div>

<style>
	.hero { display: flex; gap: 24px; flex-wrap: wrap; margin-bottom: 24px; }
	.hero img, .ph { width: 196px; height: 196px; border-radius: 12px; background: var(--surface-2); object-fit: cover; }
	.hero h2 { margin-bottom: 8px; }
	.hero p { font-size: 16px; margin-bottom: 4px; }
	.under { text-decoration: underline; color: var(--text); }
	.counts { display: flex; gap: 20px; }
	.counts span { display: inline-flex; align-items: center; gap: 6px; }
	.buttons { display: flex; gap: 8px; margin-top: 12px; flex-wrap: wrap; }
	.tips { display: grid; grid-template-columns: repeat(auto-fit, minmax(230px, 1fr)); gap: 24px; margin: 20px 0 40px; }
	.tip { background: var(--surface-1); border: 1px solid var(--line); border-radius: 12px; padding: 16px; min-height: 252px; display: flex; flex-direction: column; gap: 12px; }
	.tip-head { display: flex; align-items: center; gap: 12px; }
	.tip-head span { width: 40px; height: 40px; border-radius: 50%; background: var(--chip); display: grid; place-items: center; }
	.action { margin-top: auto; align-self: flex-start; font-weight: 700; padding: 6px 10px; }
	.snapshot { border: 1px solid var(--line); border-radius: 12px; padding: 24px; }
	.snapshot-head { display: flex; justify-content: space-between; gap: 12px; flex-wrap: wrap; }
	.metrics { display: flex; gap: 24px; margin: 12px 0; }
	.metrics button { display: flex; flex-direction: column; align-items: center; gap: 4px; padding: 0 16px 8px; border-bottom: 2px solid transparent; font-weight: 600; }
	.metrics button.on { border-color: #fff; }
	.metrics b { font-size: 20px; }
</style>
