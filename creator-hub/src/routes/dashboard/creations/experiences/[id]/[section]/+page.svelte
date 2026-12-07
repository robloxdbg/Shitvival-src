<script>
	import { page } from '$app/state';
	import { experience } from '$lib/nav.js';
	import { hub } from '$lib/state.svelte.js';
	import Unavailable from '$lib/components/Unavailable.svelte';

	let label = $derived(experience.find(([, slug]) => slug === page.params.section)?.[0]);
	$effect(() => {
		hub.crumbs = [{ label: 'Creations', href: '/dashboard/creations' }, { label: label ?? 'Not found' }];
	});
</script>

<Unavailable what={label ?? 'This page'} />
