module.exports = {
  docs: [
    'intro',
    {type: 'category', label: 'Get started', items: [
      'getting-started/installation', 'getting-started/first-session', 'getting-started/samples',
    ]},
    {type: 'category', label: 'Fundamentals', items: [
      'guides/connections', 'guides/prefabs-components', 'concepts/authority', 'guides/spawning',
    ]},
    {type: 'category', label: 'Components', items: [
      'components/network-manager', 'components/transport', 'components/network-object',
      'components/network-behaviour', 'components/network-prefabs-list', 'components/network-transform',
      'components/network-rigidbody', 'components/network-animator', 'components/network-interest-source',
      'components/predicted-character-controller', 'components/network-diagnostics', 'components/network-simulator',
    ]},
    {type: 'category', label: 'State and messages', items: [
      'guides/network-variables', 'guides/rpcs',
    ]},
    {type: 'category', label: 'Movement and simulation', items: [
      'guides/movement', 'guides/physics-animation', 'guides/prediction',
    ]},
    {type: 'category', label: 'Shards and deployment', items: [
      'guides/interest-handoffs', 'deployment/native-soccer', 'troubleshooting',
    ]},
    {type: 'category', label: 'Extension points', items: [
      'components/predicted-behaviour', 'components/attributed-predicted-behaviour',
      'components/world-backend-provider', 'components/network-transport-provider',
    ]},
    {type: 'category', label: 'Reference', items: [
      'reference/api', 'reference/backends',
    ]},
  ],
};
