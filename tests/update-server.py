"""模拟 GitHub 发行版地址，只用于更新测试。mode 文件：bad=版本不符 cut=下载中断 good=正常"""
import http.server, os, sys
d = sys.argv[1]
class H(http.server.BaseHTTPRequestHandler):
    def do_HEAD(s): s.go(False)
    def do_GET(s): s.go(True)
    def go(s, body):
        if s.path == '/releases/latest':
            s.send_response(302); s.send_header('Location', 'http://127.0.0.1:8791/releases/tag/v2.9.9'); s.end_headers(); return
        if s.path != '/releases/download/v2.9.9/Voluma.exe': s.send_error(404); return
        m = open(os.path.join(d, 'mode')).read().strip(); b = open(os.path.join(d, 'old.bin' if m == 'bad' else 'new.bin'), 'rb').read()
        s.send_response(200); s.send_header('Content-Length', str(len(b))); s.end_headers(); s.wfile.write(b[:len(b) // 2] if m == 'cut' else b)
    def log_message(s, *a): pass
http.server.ThreadingHTTPServer(('127.0.0.1', 8791), H).serve_forever()
