import { sveltekit } from '@sveltejs/kit/vite';
import { defineConfig } from 'vite';

export default defineConfig({
	plugins: [sveltekit()],
	// `npm run dev` talks to a running platform (API_URL, default the local API).
	server: {
		proxy: {
			'/creator-hub/api': process.env.API_URL || 'http://localhost:12000',
			'/_h': process.env.API_URL || 'http://localhost:12000',
			'/game-media': process.env.API_URL || 'http://localhost:12000'
		}
	}
});
