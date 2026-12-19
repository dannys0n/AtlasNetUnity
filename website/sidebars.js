module.exports = {
  docs: [
    'intro',
    {type: 'category', label: 'Get started', items: [
      'getting-started/installation', 'getting-started/first-session', 'getting-started/samples',
    ]},
    {type: 'category', label: 'Fundamentals', items: [
      'concepts/authority', 'guides/prefabs-components', 'guides/spawning',
    ]},
    {type: 'category', label: 'State and messages', items: [
      'guides/network-variables', 'guides/rpcs',
    ]},
    {type: 'category', label: 'Movement and simulation', items: [
      'guides/movement', 'guides/prediction', 'guides/physics-animation', 'guides/interest-handoffs',
    ]},
    {type: 'category', label: 'Deploy and test', items: [
      'deployment/native-soccer', 'troubleshooting',
    ]},
    {type: 'category', label: 'Reference', items: [
      'reference/api', 'reference/backends',
    ]},
  ],
};
