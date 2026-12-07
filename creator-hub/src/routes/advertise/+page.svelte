<script>
	import { hub } from '$lib/state.svelte.js';
	import Unavailable from '$lib/components/Unavailable.svelte';
	hub.crumbs = [{ label: 'Ads' }];
</script>

<Unavailable what="Ads Manager" />
