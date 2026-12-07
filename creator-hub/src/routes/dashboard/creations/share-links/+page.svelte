<script>
	import { hub } from '$lib/state.svelte.js';
	import Unavailable from '$lib/components/Unavailable.svelte';
	hub.crumbs = [{ label: 'Share links' }];
</script>

<Unavailable what="Share links" />
