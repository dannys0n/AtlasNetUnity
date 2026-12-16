mergeInto(LibraryManager.library, {
    $AtlasNetWebSocket: { connection: null },

    AtlasNetWebSocketOpen__deps: ['$AtlasNetWebSocket'],
    AtlasNetWebSocketOpen: function (url) {
        if (AtlasNetWebSocket.connection) return -1;
        try {
            var socket = new WebSocket(UTF8ToString(url), ['binary']);
            var connection = { socket: socket, status: 0, chunks: [], head: 0, offset: 0, pending: 0 };
            AtlasNetWebSocket.connection = connection;
            socket.binaryType = 'arraybuffer';
            socket.onopen = function () { connection.status = 1; };
            socket.onclose = socket.onerror = function () { connection.status = -1; };
            // Websockify chunks need not coincide with AtlasNet frame boundaries.
            var empty = new Uint8Array(0), tail = empty;
            var nextSweep = 1024 * 1024;
            connection.compact = function () {
                var poses = new Map(), snapshots = new Set(), kept = [];
                function id(view, start) {
                    return view.getUint32(start, true) + ':' + view.getUint32(start + 4, true);
                }
                // Work backwards. Keep whole frames so checksums and ordered events stay intact.
                for (var i = connection.chunks.length - 1; i >= connection.head; --i) {
                    var frame = connection.chunks[i], keep = true;
                    var v = new DataView(frame.buffer, frame.byteOffset, frame.length);
                    var signal = frame.length >= 33 && v.getUint16(11,true) === 7 ? v.getUint32(21,true) : 0;
                    if (signal === 0x41550a && frame.length >= 46) {
                        var entries = [], offset = 46, tick = v.getUint32(41,true);
                        for (var j = 0; j < frame[45] && offset + 42 <= frame.length; j++) {
                            var flags = frame[offset+13];
                            entries.push([id(v,offset) + ':' + v.getUint32(offset+8,true) + ':' + frame[offset+12], flags]);
                            offset += (flags & 4) ? 54 : 42;
                        }
                        if (entries.length && entries.length === frame[45] && offset === frame.length) {
                            keep = false;
                            for (var k = 0; k < entries.length; ++k) {
                                var pair = entries[k];
                                for (var bit = 1; bit <= 4; bit *= 2) {
                                    if (!(pair[1] & bit)) continue;
                                    var key = pair[0] + ':' + bit, last = poses.get(key);
                                    if (last === undefined || ((tick - last) | 0) > 0) {
                                        poses.set(key, tick);
                                        keep = true;
                                    }
                                }
                            }
                        }
                    } else if (signal === 0x415501 && frame.length >= 53) {
                        var entity = id(v,33) + ':' + v.getUint32(49,true);
                        keep = !snapshots.has(entity);
                        snapshots.add(entity);
                    } else if (signal !== 0x415508 && signal !== 0x415506 && !(signal === 0x415509 && frame.length === 37)) {
                        // Never compact across lifecycle changes, RPCs or variable writes.
                        snapshots.clear();
                        poses.clear();
                    }
                    if (keep) kept.push(frame.slice());
                    else connection.pending -= frame.length;
                }
                connection.chunks = kept.reverse();
                connection.head = 0;
                nextSweep = connection.pending + 1024 * 1024;
            };
            socket.onmessage = function (event) {
                if (!(event.data instanceof ArrayBuffer) ||
                    connection.pending + tail.length + event.data.byteLength > 32 * 1024 * 1024) {
                    connection.status = -1;
                    socket.close(1000);
                    return;
                }
                if (event.data.byteLength === 0) return;
                var bytes = new Uint8Array(event.data);
                if (tail.length) {
                    var joined = new Uint8Array(tail.length + bytes.length);
                    joined.set(tail);
                    joined.set(bytes, tail.length);
                    bytes = joined;
                }
                var view = new DataView(bytes.buffer), pos = 0;
                while (pos + 21 <= bytes.length) {
                    var end = pos + 21 + view.getUint32(pos + 17, true);
                    if (end > bytes.length) break;
                    connection.chunks.push(bytes.subarray(pos, end));
                    pos = end;
                }
                tail = pos === bytes.length ? empty : bytes.slice(pos);
                if (document.hidden) connection.resume = true;
                connection.pending += pos;
                if (connection.pending >= nextSweep) {
                    connection.compact();
                    connection.resume = true;
                }
            };
            return 1;
        } catch (error) {
            return -1;
        }
    },

    AtlasNetWebSocketClose__deps: ['$AtlasNetWebSocket'],
    AtlasNetWebSocketClose: function () {
        var connection = AtlasNetWebSocket.connection;
        AtlasNetWebSocket.connection = null;
        if (connection) connection.socket.close();
    },

    AtlasNetWebSocketHidden__deps: ['$AtlasNetWebSocket'],
    AtlasNetWebSocketHidden: function () {
        var c = AtlasNetWebSocket.connection;
        if (document.hidden) { c.resume = true; return 1; }
        if (!c.resume && c.pending < 256 * 1024) return 0;
        c.compact();
        c.resume = false;
        return 2;
    },

    AtlasNetWebSocketStatus__deps: ['$AtlasNetWebSocket'],
    AtlasNetWebSocketStatus: function () {
        var connection = AtlasNetWebSocket.connection;
        return connection ? connection.status : -1;
    },

    // Only copy complete frames. Leave an oversized first frame for the streaming reader.
    AtlasNetWebSocketBatch__deps: ['$AtlasNetWebSocket'],
    AtlasNetWebSocketBatch: function (buffer, capacity, limit) {
        var c = AtlasNetWebSocket.connection;
        if (c.offset || !c.pending) return 0;
        var copied = 0;
        while (limit-- > 0 && c.head < c.chunks.length) {
            var frame = c.chunks[c.head];
            if (frame.length > capacity - copied) break;
            HEAPU8.set(frame, buffer + copied);
            copied += frame.length;
            c.chunks[c.head++] = null;
        }
        c.pending -= copied;
        if (!c.pending) {
            c.chunks.length = 0;
            c.head = 0;
        } else if (c.head > 64) {
            c.chunks = c.chunks.slice(c.head);
            c.head = 0;
        }
        return copied || -1;
    },

    AtlasNetWebSocketRead__deps: ['$AtlasNetWebSocket'],
    AtlasNetWebSocketRead: function (buffer, offset, count) {
        var connection = AtlasNetWebSocket.connection;
        var copied = 0;
        while (copied < count && connection.pending > 0) {
            var chunk = connection.chunks[connection.head];
            var size = Math.min(count - copied, chunk.length - connection.offset);
            HEAPU8.set(chunk.subarray(connection.offset, connection.offset + size), buffer + offset + copied);
            copied += size;
            connection.offset += size;
            connection.pending -= size;
            if (connection.offset === chunk.length) {
                connection.chunks[connection.head++] = null;
                connection.offset = 0;
            }
        }
        if (connection.head > 64 || (connection.head > 0 && connection.pending === 0)) {
            connection.chunks = connection.chunks.slice(connection.head);
            connection.head = 0;
        }
        return copied;
    },

    AtlasNetWebSocketSend__deps: ['$AtlasNetWebSocket'],
    AtlasNetWebSocketSend: function (buffer, count) {
        var connection = AtlasNetWebSocket.connection;
        if (!connection || connection.socket.readyState !== WebSocket.OPEN) return -1;
        if (connection.socket.bufferedAmount >= 1024 * 1024) return 0;
        try {
            connection.socket.send(HEAPU8.subarray(buffer, buffer + count));
            return 1;
        } catch (error) {
            return -1;
        }
    }
});
