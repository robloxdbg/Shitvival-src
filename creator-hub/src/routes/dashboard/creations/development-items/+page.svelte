<script>
	import { hub } from '$lib/state.svelte.js';
	import Items from '$lib/components/Items.svelte';
	hub.crumbs = [{ label: 'Development items' }];
	const groups = [
		['All', null],
		['Models', ['Model']],
		['Decals', ['Decal', 'Image']],
		['Audio', ['Audio']],
		['Meshes', ['Mesh', 'MeshPart']],
				['Animations', ['Animation']]
	];
</script>

<Items {groups} empty="Add development items" uploads={[['Decal', 'Decal', '.png'], ['Audio', 'Audio', '.mp3,.ogg,.wav'], ['Model', 'Model', '.rbxm,.rbxmx']]} />
