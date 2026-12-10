from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer


class WebBuildHandler(SimpleHTTPRequestHandler):
    def end_headers(self):
        self.send_header("Cache-Control", "no-cache")
        super().end_headers()


if __name__ == "__main__":
    handler = partial(WebBuildHandler, directory="/site")
    with ThreadingHTTPServer(("0.0.0.0", 8094), handler) as server:
        server.serve_forever()
