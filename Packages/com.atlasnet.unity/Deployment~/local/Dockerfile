FROM ubuntu:26.04
RUN apt-get update && apt-get install -y --no-install-recommends libstdc++6 libatomic1 && rm -rf /var/lib/apt/lists/*
WORKDIR /opt/atlasnet
ENV LD_LIBRARY_PATH=/opt/atlasnet
COPY --from=binaries /AtlasNetNode /AtlasNetShardWorker /AtlasNetSteamNetSock.so /AtlasNetUnityShard.so /libAtlasNetModule.so ./
RUN chmod +x AtlasNetNode AtlasNetShardWorker
ENTRYPOINT ["/opt/atlasnet/AtlasNetNode"]
