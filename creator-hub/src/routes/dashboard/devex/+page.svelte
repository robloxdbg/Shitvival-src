<script>
	import { hub } from '$lib/state.svelte.js';
	import Unavailable from '$lib/components/Unavailable.svelte';
	hub.crumbs = [{ label: 'DevEx' }];
</script>

<Unavailable what="DevEx (cashing out)" />
