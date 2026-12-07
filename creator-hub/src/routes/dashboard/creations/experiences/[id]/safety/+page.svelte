<script>
	import { page } from '$app/state';
	import { base } from '$app/paths';
	import { api } from '$lib/api.js';
	import { hub } from '$lib/state.svelte.js';

	$effect(() => {
		const id = page.params.id;
		api(`projects/${id}`)
			.then((p) => (hub.crumbs = [{ label: 'Creations', href: '/dashboard/creations' }, { label: p.name, href: `/dashboard/creations/experiences/${id}/overview` }, { label: 'Safety' }]))
			.catch(() => {});
	});
	let root = $derived(`${base}/dashboard/creations/experiences/${page.params.id}`);
</script>

<div class="content">
	<h3>Safety</h3>
	<p><a class="link" href="{root}/configure">Who can join</a> — make the experience public or private.</p>
	<p><a class="link" href="{root}/moderation">Bans</a> — keep specific users out.</p>
	<p class="muted">Age ratings and the maturity questionnaire aren't available.</p>
</div>

<style>
	p { margin-top: 12px; }
</style>
