WORKDIR /opt/atlasnet
COPY --from=unity /AtlasNetServer.x86_64 /UnityPlayer.so /libdecor*.so* ./unity/
COPY --from=unity /AtlasNetServer_Data/ ./unity/AtlasNetServer_Data/
RUN chmod +x unity/AtlasNetServer.x86_64
ENV ATLASNET_UNITY_SERVER=/opt/atlasnet/unity/AtlasNetServer.x86_64
COPY node.yaml cluster.yaml ./
