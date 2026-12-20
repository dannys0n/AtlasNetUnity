# Manager and packet checks

Use a disposable Unity 6000.7 LTS project with the package installed. Copy AtlasNetSessionChecks.cs into Assets/Editor, then start Unity with these arguments.

```
-batchmode -projectPath "<project>" -executeMethod AtlasNetSessionChecks.Run -logFile "<log>"
```

Omit -quit because the checks enter Play Mode and exit with their own status. The run creates a temporary avatar prefab, exercises the host, disconnects and reconnects, then feeds recorded-format packets to an in-memory native client adapter. Look for ATLASNET_NATIVE_SIGNAL_OK and ATLASNET_PLAYMODE_OK. No external ingress, network or cloud services are involved.
