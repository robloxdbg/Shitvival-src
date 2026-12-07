<script>
	import { base } from '$app/paths';
	import { api, thumbnails } from '$lib/api.js';
	import { hub } from '$lib/state.svelte.js';
	import Icon from '$lib/components/Icon.svelte';
	import { art, videos, articles, stories } from '$lib/media.js';
	import ExperienceCard from '$lib/components/ExperienceCard.svelte';

	hub.crumbs = [{ label: 'Home' }];
	let intro = $state(true);
	let updates = $state(true);
	let playing = $state(null); // the video being watched
	try {
		intro = localStorage.getItem('hub-intro') !== 'closed';
	} catch {
		/* no storage: show it */
	}
	function dismiss() {
		intro = false;
		try {
			localStorage.setItem('hub-intro', 'closed');
		} catch {
			/* only for this visit */
		}
	}
	let pictures = $state({});
	const load = api('projects').then((r) => {
		thumbnails('games', r.projects.slice(0, 4).map((p) => p.id)).then((t) => (pictures = t));
		return r.projects;
	});
</script>

<div class="home" class:wide={!updates}>
	<div class="left">
		{#if intro}
			<section class="intro">
				<div class="intro-head">
					<div>
						<h2>Get Started</h2>
						<p>Make an experience, then open it in Studio</p>
					</div>
					<button aria-label="Dismiss" onclick={dismiss}><Icon name="regular-x" /></button>
				</div>
				<div class="intro-body">
					<button class="video" aria-label="Play {videos[2].title}" style="background-image:url({videos[2].image})" onclick={() => (playing = videos[2])}><span><Icon name="play" /></span></button>
					<div class="studio">
						<img src={art.studioLogo} alt="" width="48" height="48" />
						<h3>Get Roblox Studio</h3>
						<p class="muted">Use our all-in-one creation engine to build anything you can imagine</p>
						<a class="btn light large" href="/download" data-sveltekit-reload><Icon name="regular-arrow-down-to-line" /> Download</a>
					</div>
				</div>
			</section>
		{/if}

		<div class="row-head">
			<a href="{base}/dashboard/creations"><h3>Experiences</h3><Icon name="chevron-right" /></a>
			<button class="btn outline" onclick={() => (hub.creating = true)}>Create Experience <Icon name="regular-arrow-up-right-from-square" size={16} /></button>
		</div>
		{#await load}
			<p class="muted">Loading…</p>
		{:then projects}
			<div class="cards">
				{#each projects.slice(0, 2) as project (project.id)}
					<ExperienceCard {project} picture={pictures[project.id]} />
				{/each}
				<div class="build">
					<img class="art" src={art.studio} alt="" />
					<h3>Build anything you can imagine</h3>
					<p>Studio is an all-in-one tool for building on Roblox. Try making something today!</p>
					<a class="btn light large" href="/download" data-sveltekit-reload><Icon name="studio" size={16} /> Launch Studio</a>
				</div>
			</div>
		{:catch e}
			<p class="error">{e.message}</p>
		{/await}

		<h3 class="section">Watch and learn</h3>
		<div class="row">
			{#each videos as v (v.youtube)}
				<button class="feed" onclick={() => (playing = v)}><img src={v.image} alt="" loading="lazy" /><span>{v.title}</span></button>
			{/each}
		</div>
		<h3 class="section">Read</h3>
		<div class="row">
			{#each articles as a (a.url)}
				<a class="feed" href={a.url} target="_blank" rel="noopener"><img src={a.image} alt="" loading="lazy" /><span>{a.title}</span></a>
			{/each}
		</div>
		<h3 class="section">Creator stories</h3>
		<div class="row stories">
			{#each stories as s (s)}<img src={s} alt="Creator story" loading="lazy" />{/each}
		</div>
		<div class="starts">
			<a href="{base}/dashboard/creations"><img src={art.build} alt="" /><b>Build</b></a>
			<a href="{base}/store"><img src={art.store} alt="" /><b>Browse the Store</b></a>
		</div>
	</div>

	{#if updates}
		<aside class="updates">
			<div class="updates-head">
				<h3>Updates</h3>
				<span class="spacer"></span>
				<a href="{base}/updates">View all</a>
				<button aria-label="Close updates" onclick={() => (updates = false)}><Icon name="regular-x" size={16} /></button>
			</div>
			<div class="list">
				<p class="muted">No updates have been posted yet.</p>
			</div>
		</aside>
	{/if}
</div>

{#if playing}
	<div class="player">
		<button class="shade" aria-label="Close video" onclick={() => (playing = null)}></button>
		<div class="frame">
			<button class="btn" onclick={() => (playing = null)}>Close</button>
			<iframe title={playing.title} src="https://www.youtube-nocookie.com/embed/{playing.youtube}?autoplay=1" allow="autoplay; encrypted-media; picture-in-picture" allowfullscreen></iframe>
		</div>
	</div>
{/if}

<svelte:window onkeydown={(e) => e.key === 'Escape' && (playing = null)} />

<style>
	.left { min-width: 0; }
	.section { margin: 40px 0 16px; }
	.row { display: grid; grid-auto-flow: column; grid-auto-columns: 248px; gap: 16px; overflow-x: auto; padding-bottom: 8px; }
	.feed { display: flex; flex-direction: column; gap: 8px; text-align: left; font-weight: 600; align-self: start; }
	.feed img { width: 248px; height: 138px; object-fit: cover; border-radius: 8px; }
	.stories { grid-auto-columns: 126px; }
	.stories img { width: 126px; height: 218px; object-fit: cover; border-radius: 12px; }
	.starts { display: flex; gap: 24px; margin-top: 40px; flex-wrap: wrap; }
	.starts a { display: flex; align-items: center; gap: 12px; }
	.starts img { width: 125px; height: 125px; object-fit: contain; }
	.build .art { width: min(297px, 100%); align-self: center; }
	.player { position: fixed; inset: 0; z-index: 20; display: grid; place-items: center; padding: 16px; }
	.player .shade { position: absolute; inset: 0; background: rgba(0, 0, 0, 0.8); cursor: default; }
	.frame { position: relative; width: min(960px, 100%); display: flex; flex-direction: column; gap: 8px; align-items: flex-end; }
	iframe { width: 100%; aspect-ratio: 16 / 9; border: 0; border-radius: 12px; background: #000; }
	.home { display: grid; grid-template-columns: minmax(0, 1fr) 330px; gap: 24px; padding: 8px 24px 24px 32px; align-items: start; }
	.home.wide { grid-template-columns: minmax(0, 1fr); }
	.intro { background: var(--surface-1); border-radius: 12px; padding: 24px; margin-bottom: 48px; }
	.intro-head { display: flex; justify-content: space-between; align-items: flex-start; margin-bottom: 20px; }
	.intro-head h2 { margin-bottom: 4px; }
	.intro-body { display: grid; grid-template-columns: repeat(auto-fit, minmax(260px, 1fr)); gap: 16px; }
	.video { background: #000 center / cover; border-radius: 12px; min-height: 280px; display: grid; place-items: center; }
	.video span { width: 48px; height: 48px; border-radius: 50%; background: #fff; color: #000; display: grid; place-items: center; }
	.studio { background: var(--surface-2); border: 1px solid var(--line); border-radius: 12px; padding: 24px 48px; display: flex; flex-direction: column; align-items: center; justify-content: center; text-align: center; }
	.studio h3 { margin: 12px 0 4px; }
	.studio .btn { margin-top: 16px; }
	.row-head { display: flex; justify-content: space-between; align-items: center; gap: 12px; flex-wrap: wrap; margin-bottom: 16px; }
	.row-head a { display: flex; align-items: center; gap: 6px; }
	.cards { display: flex; gap: 16px; flex-wrap: wrap; align-items: stretch; }
	.build { flex: 1; min-width: 300px; border: 1px solid var(--line-2); border-radius: 12px; padding: 48px; display: flex; flex-direction: column; gap: 12px; justify-content: center; align-items: flex-start; }
	.build h3 { font-size: 24px; line-height: 32px; }
	.updates-head { display: flex; align-items: center; gap: 12px; margin-bottom: 12px; font-weight: 600; }
	.spacer { flex: 1; }
	.list { border: 1px solid var(--line); border-radius: 12px; padding: 20px; min-height: 560px; }
	@media (max-width: 1200px) {
		.home { grid-template-columns: minmax(0, 1fr); }
		.list { min-height: 0; }
	}
</style>
