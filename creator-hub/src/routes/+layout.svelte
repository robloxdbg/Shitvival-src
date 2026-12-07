<script>
	import { page } from '$app/state';
	import { base } from '$app/paths';
	import { goto } from '$app/navigation';
	import { api, thumbnails } from '$lib/api.js';
	import { hub } from '$lib/state.svelte.js';
	import { main, sections, tools } from '$lib/nav.js';
	import Icon from '$lib/components/Icon.svelte';
	import ExperienceNav from '$lib/components/ExperienceNav.svelte';
	import CreateExperienceModal from '$lib/components/CreateExperienceModal.svelte';
	import '$lib/icons.css';
	import '../app.css';

	let { children } = $props();
	let failed = $state('');
	let headshot = $state('');
	let hidden = $state(false);
	let allTools = $state(false);
	let account = $state(false);

	api('session')
		.then(async (r) => {
			hub.user = r.user;
			if (r.user) headshot = (await thumbnails('users', [r.user.id]))[r.user.id] ?? '';
		})
		.catch((e) => (failed = e.message));

	let path = $derived(page.url.pathname.slice(base.length).replace(/\/$/, '') || '/');
	const under = (prefix) => (prefix === '/' ? path === '/' : path === prefix || path.startsWith(prefix + '/'));
	const active = (item) => item.href && (under(item.href) || (item.also && under(item.also)));
	let experienceId = $derived(path.match(/^\/dashboard\/creations\/experiences\/(\d+)/)?.[1]);
	let section = $derived(sections.find((s) => under(s.prefix) || (s.also && under(s.also))));
	$effect(() => {
		path; // a new page closes the menus
		allTools = false;
		account = false;
	});

	function created(project) {
		hub.creating = false;
		hub.version++;
		goto(`${base}/dashboard/creations/experiences/${project.id}/overview`);
	}
	const external = (href) => href.startsWith('http');
</script>

<svelte:window onkeydown={(e) => e.key === 'Escape' && ((allTools = false), (account = false))} />

<div class="shell">
	{#if !hidden}
		<aside class="sidebar">
			<a class="logo" href="{base}/"><Icon name="roblox" /><span>CREATOR</span></a>
			{#if hub.user}
				<button class="item switcher" onclick={() => (account = !account)} aria-expanded={account}>
					{#if headshot}<img class="face" src={headshot} alt="" />{:else}<span class="face"></span>{/if}
					<span class="name">{hub.user.displayName}</span>
					<Icon name="chevron-down" size={16} />
				</button>
				{#if account}
					<div class="menu">
						<a href="/users/{hub.user.id}/profile" data-sveltekit-reload>View profile</a>
						<a href="/my/account" data-sveltekit-reload>Settings</a>
					</div>
				{/if}
			{/if}
			{#each main as group, i (i)}
				<nav>
					{#each group as item (item.label)}
						<a class="item" class:on={active(item)} href={item.url ?? base + item.href} target={item.url ? '_blank' : undefined} rel={item.url ? 'noopener' : undefined}>
							<Icon name={active(item) && item.on ? item.on : item.icon} /><span>{item.label}</span>
						</a>
					{/each}
				</nav>
			{/each}
			<nav class="last">
				<button class="item" class:on={allTools} onclick={() => (allTools = !allTools)} aria-expanded={allTools}>
					<Icon name="regular-three-dots-horizontal" /><span>All tools</span>
				</button>
			</nav>
			<nav class="bottom">
				<a class="item" href="/home" data-sveltekit-reload><Icon name="roblox" /><span>pekora.lat</span></a>
				<a class="item" href="/download" data-sveltekit-reload><Icon name="studio" /><span>Studio</span></a>
				<button class="item" onclick={() => (hidden = true)}><Icon name="sidebar" /><span>Hide sidebar</span></button>
			</nav>
		</aside>

		{#if experienceId && hub.user}
			<ExperienceNav id={experienceId} {path} />
		{:else if section}
			<aside class="second">
				<div class="second-title">{section.title}</div>
				{#each section.links as [label, href] (href)}
					<a class="sub" class:on={path === href} href="{base}{href}">{label}</a>
				{/each}
			</aside>
		{/if}
	{/if}

	{#if allTools}
		<button class="shade" aria-label="Close all tools" onclick={() => (allTools = false)}></button>
		<div class="drawer">
			<div class="drawer-head">
				<b>All tools</b>
				<button aria-label="Close" onclick={() => (allTools = false)}><Icon name="regular-x" /></button>
			</div>
			{#each tools as row, i (i)}
				<div class="drawer-row">
					{#each row as column, j (j)}
						<div>
							{#each column as [heading, href, links] (heading)}
								<a class="drawer-heading" href={external(href) ? href : base + href}>{heading}</a>
								{#each links as [label, to] (label)}
									<a class="drawer-link" href={base + to}>{label}</a>
								{/each}
							{/each}
						</div>
					{/each}
				</div>
			{/each}
		</div>
	{/if}

	<div class="main">
		<header class="top">
			<button class="toggle" aria-label={hidden ? 'Show sidebar' : 'Hide sidebar'} onclick={() => (hidden = !hidden)}><Icon name="collapse" /></button>
			{#if hub.crumbs.length > 1}
				<div class="crumbs">
					{#each hub.crumbs as c, i (i)}
						{#if i}<span class="muted">/</span>{/if}
						{#if c.href}<a href="{base}{c.href}">{c.label}</a>{:else}<span>{c.label}</span>{/if}
					{/each}
				</div>
			{:else}
				<h1>{hub.crumbs[0]?.label ?? ''}</h1>
			{/if}
			<div class="spacer"></div>
			{#if hub.user}
				<a class="round" href="{base}/dashboard/creations" aria-label="Search creations"><Icon name="regular-magnifying-glass" size={24} /></a>
				<a class="round" href="/notifications" data-sveltekit-reload aria-label="Notifications"><Icon name="regular-bell" size={24} /></a>
				<a class="round" href="/users/{hub.user.id}/profile" data-sveltekit-reload aria-label="Profile">
					{#if headshot}<img class="face big" src={headshot} alt="" />{:else}<span class="face big"></span>{/if}
				</a>
			{/if}
		</header>

		<main>
			{#if failed}
				<div class="content"><p class="error">{failed}</p></div>
			{:else if hub.user}
				{#key hub.version}{@render children()}{/key}
			{:else if hub.user === null}
				<div class="empty">
					<h2>Creator Hub</h2>
					<p class="muted">Log in to see and manage your creations.</p>
					<a class="btn light large" href="/login?ReturnUrl=%2Fcreator-hub" data-sveltekit-reload>Log In</a>
				</div>
			{/if}
		</main>

		<footer>
			<span>©2026 pekora.lat</span>
			<span class="links">
				<a href="/info/terms" data-sveltekit-reload>Terms</a> ·
				<a href="/info/privacy" data-sveltekit-reload>Privacy</a>
			</span>
			<span class="spacer"></span>
			<span class="language"><Icon name="globe" size={16} /> English</span>
		</footer>
	</div>
</div>

{#if hub.creating}
	<CreateExperienceModal onclose={() => (hub.creating = false)} oncreated={created} />
{/if}

<style>
	.shell { display: flex; min-height: 100vh; align-items: flex-start; }
	.sidebar { width: 225px; flex-shrink: 0; height: 100vh; position: sticky; top: 0; display: flex; flex-direction: column; padding: 16px 12px 8px; border-right: 1px solid var(--line); overflow-y: auto; }
	.logo { display: flex; align-items: center; gap: 18px; padding: 0 14px; height: 44px; margin-bottom: 4px; font: 700 20px/1 'Builder Extended', 'Builder Sans', sans-serif; letter-spacing: 0.01em; }
	nav { display: flex; flex-direction: column; gap: 4px; padding-bottom: 8px; margin-bottom: 8px; border-bottom: 1px solid var(--line); }
	nav.last { border: 0; }
	nav.bottom { margin: auto 0 0; padding: 0; border: 0; }
	.item { display: flex; align-items: center; gap: 18px; width: 100%; height: 40px; flex-shrink: 0; padding: 0 14px; border-radius: 8px; color: var(--text-2); font-weight: 700; text-align: left; }
	.item:hover { background: var(--hover); }
	.item.on { background: var(--hover); color: var(--text-1); }
	.switcher { gap: 14px; margin-bottom: 4px; color: var(--text-1); }
	.switcher .name { flex: 1; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
	.face { width: 22px; height: 22px; border-radius: 50%; background: var(--surface-2); object-fit: cover; flex-shrink: 0; }
	.face.big { width: 32px; height: 32px; }
	.menu { display: flex; flex-direction: column; background: var(--surface-1); border-radius: 8px; margin-bottom: 8px; }
	.menu a { padding: 10px 14px; font-weight: 600; }
	.menu a:hover { background: var(--hover); }
	.second { width: 216px; flex-shrink: 0; height: 100vh; position: sticky; top: 0; border-right: 1px solid var(--line); padding: 0 12px; overflow-y: auto; }
	.second-title { height: 57px; display: flex; align-items: center; padding: 0 12px; border-bottom: 1px solid var(--line); font-size: 16px; font-weight: 600; margin-bottom: 8px; }
	.sub { display: flex; align-items: center; height: 40px; margin-bottom: 4px; padding: 0 12px; border-radius: 8px; font-weight: 600; color: var(--text-1); }
	.sub:hover, .sub.on { background: var(--hover); }
	.main { flex: 1; min-width: 0; display: flex; flex-direction: column; min-height: 100vh; }
	.top { height: 72px; display: flex; align-items: center; gap: 12px; padding: 0 28px 0 32px; flex-shrink: 0; }
	.top h1 { font-size: 24px; font-weight: 700; }
	.toggle { display: grid; place-items: center; width: 24px; height: 24px; }
	.crumbs { display: flex; gap: 10px; flex-wrap: wrap; font-size: 16px; margin-left: 6px; }
	.spacer { flex: 1; }
	.round { width: 40px; height: 40px; display: grid; place-items: center; border-radius: 50%; }
	.round:hover { background: var(--hover); }
	main { flex: 1; }
	footer { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 24px; padding: 24px 32px; color: var(--text-2); }
	footer a:hover { color: var(--text); }
	.language { display: inline-flex; align-items: center; gap: 8px; border: 1px solid var(--line); border-radius: 999px; padding: 8px 14px; font-weight: 700; color: var(--text); }
	.shade { position: fixed; inset: 0 0 0 225px; background: rgba(0, 0, 0, 0.5); z-index: 8; cursor: default; }
	.drawer { position: fixed; left: 225px; top: 0; bottom: 0; width: min(430px, calc(100vw - 225px)); background: var(--bg); border-right: 1px solid var(--line); z-index: 9; overflow-y: auto; padding: 0 16px 24px; }
	.drawer-head { display: flex; justify-content: space-between; align-items: center; height: 72px; font-size: 16px; }
	.drawer-row { display: grid; grid-template-columns: 1fr 1fr; gap: 16px; padding: 16px 0; border-top: 1px solid var(--line); }
	.drawer-heading { display: block; padding: 10px 12px; font-weight: 700; }
	.drawer-link { display: block; padding: 10px 12px 10px 24px; color: var(--text-2); }
	.drawer-heading:hover, .drawer-link:hover { background: var(--hover); border-radius: 8px; }
	@media (max-width: 900px) {
		.shell { flex-direction: column; align-items: stretch; }
		.sidebar, .second { width: 100%; height: auto; position: static; border-right: 0; border-bottom: 1px solid var(--line); padding-bottom: 8px; }
		nav { flex-direction: row; flex-wrap: wrap; }
		nav.bottom { margin: 0; }
		.item { width: auto; gap: 10px; }
		.top { padding: 0 16px; }
		.shade { left: 0; }
		.drawer { left: 0; width: 100%; }
	}
</style>
