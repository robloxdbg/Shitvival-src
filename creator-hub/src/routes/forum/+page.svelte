<script>
	import { hub } from '$lib/state.svelte.js';
	import Cat from '$lib/components/Cat.svelte';
	hub.crumbs = [{ label: 'Forum' }];
</script>

<Cat what="Forum" />
