<script>
	import { hub } from '$lib/state.svelte.js';
	import Cat from '$lib/components/Cat.svelte';
	hub.crumbs = [{ label: 'Learn' }];
</script>

<Cat what="Learn" />
