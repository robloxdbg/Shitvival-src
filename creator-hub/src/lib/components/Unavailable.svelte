<script>
	import Cat from '$lib/components/Cat.svelte';
	let { what } = $props();
</script>

<Cat {what} />
