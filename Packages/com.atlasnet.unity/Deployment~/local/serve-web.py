from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer


class WebBuildHandler(SimpleHTTPRequestHandler):
    def guess_type(self, path):
        for suffix in (".br", ".gz"):
            if path.endswith(suffix):
                path = path[:-len(suffix)]
                break
        if path.endswith(".wasm"):
            return "application/wasm"
        return super().guess_type(path)

    def end_headers(self):
        path = self.path.split("?", 1)[0]
        if path.endswith(".br"):
            self.send_header("Content-Encoding", "br")
        elif path.endswith(".gz"):
            self.send_header("Content-Encoding", "gzip")
        self.send_header("Cache-Control", "no-cache")
        super().end_headers()


if __name__ == "__main__":
    handler = partial(WebBuildHandler, directory="/site")
    with ThreadingHTTPServer(("0.0.0.0", 8094), handler) as server:
        server.serve_forever()
