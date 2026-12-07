export const main = [
	[
		{ label: 'Home', href: '/', icon: 'home', on: 'home-filled' },
		{ label: 'Creations', href: '/dashboard/creations', icon: 'folder', on: 'folder-filled' },
		{ label: 'Learn', href: '/learn', icon: 'book' },
		{ label: 'Store', href: '/store', icon: 'regular-shopping-basket', on: 'filled-shopping-basket' },
		{ label: 'Forum', href: '/forum', icon: 'forum' },
		{ label: 'Updates', href: '/updates', icon: 'megaphone' }
	],
	[
		{ label: 'Finances', href: '/dashboard/devex', also: '/dashboard/transactions', icon: 'dollar' },
		{ label: 'Analytics', href: '/dashboard/analytics', icon: 'bars' },
		{ label: 'Ads', href: '/advertise', icon: 'target' }
	]
];

/** The second column, by section. */
export const sections = [
	{
		prefix: '/dashboard/creations',
		title: 'Creations',
		links: [
			['Experiences', '/dashboard/creations'],
			['Share links', '/dashboard/creations/share-links'],
			['Avatar items', '/dashboard/creations/avatar-items'],
			['Development items', '/dashboard/creations/development-items']
		]
	},
	{
		prefix: '/dashboard/analytics',
		title: 'Analytics',
		links: [['Experiences', '/dashboard/analytics']]
	},
	{
		prefix: '/dashboard/devex',
		also: '/dashboard/transactions',
		title: 'Finances',
		links: [
			['DevEx', '/dashboard/devex'],
			['Transactions', '/dashboard/transactions']
		]
	},
	{ prefix: '/store', title: 'Store', links: [['Home', '/store']] }
];

/** The experience pages' second column: [label, path under the experience, or its sub-entries]. */
export const experience = [
	['Overview', 'overview'],
	['Publish settings', 'publish-settings'],
	['Configurations', 'configure'],
	['Thumbnails', 'thumbnails'],
	['Analytics', 'analytics'],
	['Custom dashboards', 'custom-dashboards'],
	['Monetization', 'monetization'],
	['Monitoring', 'monitoring'],
	['Activity history', 'activity-history'],
	['Audience', 'audience'],
	['Engagement', 'engagement'],
	['Moderation', 'moderation'],
	['Safety', 'safety'],
	['Promotion', 'promotion']
];

/** The "All tools" drawer: columns of [heading, href, [children]]. Entries without a page here are left out. */
export const tools = [
	[
		[['Creations', '/dashboard/creations', [['Experiences', '/dashboard/creations'], ['Avatar items', '/dashboard/creations/avatar-items'], ['Development items', '/dashboard/creations/development-items'], ['Share links', '/dashboard/creations/share-links']]]],
		[['Store', '/store', [['Models', '/store'], ['Audio', '/store'], ['Decals', '/store']]]]
	],
	[
		[['Finance', '/dashboard/transactions', [['DevEx', '/dashboard/devex'], ['Transactions', '/dashboard/transactions']]]],
		[['Analytics', '/dashboard/analytics', []], ['Ads', '/advertise', []]]
	],
	[
		[['Learn', '/learn', []]],
		[['Forum', '/forum', []], ['Updates', '/updates', []]]
	]
];
