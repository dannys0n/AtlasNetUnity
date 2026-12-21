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
      'components/network-manager', 'components/transport', 'components/network-transform', 'guides/physics-animation',
    ]},
    {type: 'category', label: 'State and messages', items: [
      'guides/network-variables', 'guides/rpcs',
    ]},
    {type: 'category', label: 'Movement and simulation', items: [
      'guides/movement', 'guides/prediction',
    ]},
    {type: 'category', label: 'Shards and deployment', items: [
      'guides/interest-handoffs', 'deployment/native-soccer', 'troubleshooting',
    ]},
    {type: 'category', label: 'Reference', items: [
      'reference/api', 'reference/backends',
    ]},
  ],
};
