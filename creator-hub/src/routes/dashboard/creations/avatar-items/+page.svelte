<script>
	import { hub } from '$lib/state.svelte.js';
	import Items from '$lib/components/Items.svelte';
	hub.crumbs = [{ label: 'Avatar items' }];
	const groups = [
		['All', null],
		['Body', ['Head', 'Face', 'Torso', 'RightArm', 'LeftArm', 'LeftLeg', 'RightLeg', 'DynamicHead']],
		['Clothing', ['Shirt', 'Pants', 'TShirtAccessory', 'ShirtAccessory', 'PantsAccessory', 'JacketAccessory', 'SweaterAccessory', 'ShortsAccessory']],
		['Accessories', ['Hat', 'HairAccessory', 'FaceAccessory', 'NeckAccessory', 'ShoulderAccessory', 'FrontAccessory', 'BackAccessory', 'WaistAccessory', 'Gear']],
		['Animations', ['ClimbAnimation', 'DeathAnimation', 'FallAnimation', 'IdleAnimation', 'JumpAnimation', 'RunAnimation', 'SwimAnimation', 'WalkAnimation', 'PoseAnimation', 'MoodAnimation', 'EmoteAnimation']],
		['Classics', ['TShirt', 'Shirt', 'Pants']]
	];
</script>

<Items {groups} empty="Add avatar items" uploads={[['Shirt', 'Classic Shirt', '.png'], ['Pants', 'Classic Pants', '.png'], ['TShirt', 'Classic T-Shirt', '.png']]} />
