FROM ubuntu:26.04
RUN apt-get update && apt-get install -y --no-install-recommends libstdc++6 libatomic1 && rm -rf /var/lib/apt/lists/*
WORKDIR /opt/atlasnet
ENV LD_LIBRARY_PATH=/opt/atlasnet
COPY runtime/ ./
RUN chmod +x AtlasNetNode AtlasNetShardWorker unity/AtlasNetServer.x86_64
ENV ATLASNET_UNITY_SERVER=/opt/atlasnet/unity/AtlasNetServer.x86_64
ENTRYPOINT ["/opt/atlasnet/AtlasNetNode"]
