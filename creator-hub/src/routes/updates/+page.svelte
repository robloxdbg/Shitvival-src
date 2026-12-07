<script>
	import { hub } from '$lib/state.svelte.js';
	import Cat from '$lib/components/Cat.svelte';
	hub.crumbs = [{ label: 'Updates' }];
</script>

<Cat what="Updates" />
