<script>
	let { checked = $bindable(false), label } = $props();
</script>

<button type="button" role="switch" aria-checked={checked} onclick={() => (checked = !checked)}>
	<span class="track" class:on={checked}><span class="knob"></span></span>{label}
</button>

<style>
	button { display: inline-flex; align-items: center; gap: 12px; font-size: 16px; height: 40px; }
	.track { width: 44px; height: 24px; border-radius: 999px; background: var(--chip); padding: 2px; display: block; }
	.knob { display: block; width: 20px; height: 20px; border-radius: 50%; background: #fff; transition: transform 0.15s; }
	.on { background: var(--accent); }
	.on .knob { transform: translateX(20px); }
</style>
