# Fake VIDA for local testing only (docker compose service "fake-vida", http://localhost:8061/api). Never point a real server at it.
# POST /api/accounts/authenticate {"userId", "password", "facilityGroupId", "facilityId"}, as the real VIDA, with CORS for the browser.
# Any user ID with password "ok" signs in; the app then reads that user's roles from the dev HIS (SENTRY):
#   7001 admin (ADMINISTRATORS) · 6001 admin (MEDICAL ADMINISTRATOR, global) · 5101 doctor (Dr. Maya Aziz) · 5102 doctor (Dr. Faisal Qureshi)
#   6002, 6003, 6004 no listed role (OR NURSE): the "can't use OR Tracker yet" panel · any unknown ID: no roles at all
# User 5005 gets the one-time code step first: code 123456.
# Tokens are HS256 with a key only this fake knows (like the real VIDA, whose key the app does not have).
import base64, hashlib, hmac, json, sys, time
from http.server import BaseHTTPRequestHandler, HTTPServer

KEY = b'fake-vida-key-nobody-else-knows-0123456789'
def b64(b): return base64.urlsafe_b64encode(b).rstrip(b'=').decode()
def jwt(user, group, facility):
    now = int(time.time())
    head = b64(json.dumps({"alg": "HS256", "typ": "JWT"}).encode())
    body = b64(json.dumps({"sub": str(user), "id": str(user), "email": f"user{user}@example.test", "Name": f"TEST USER {user}",
                           "EmployeeId": "1485", "FacilityGroupId": str(group), "FacilityId": str(facility), "DoctorId": "0",
                           "SESSIONID": "fake-session", "nbf": now, "iat": now, "exp": now + 7 * 86400}).encode())
    sig = b64(hmac.new(KEY, f"{head}.{body}".encode(), hashlib.sha256).digest())
    return f"{head}.{body}.{sig}"

class H(BaseHTTPRequestHandler):
    def cors(self):
        self.send_header('Access-Control-Allow-Origin', self.headers.get('Origin') or '*')
        self.send_header('Access-Control-Allow-Methods', 'POST, GET, OPTIONS')
        self.send_header('Access-Control-Allow-Headers', 'Content-Type, Accept, Authorization')
        self.send_header('Vary', 'Origin')
    def send(self, ans, code=200):
        raw = json.dumps(ans).encode()
        self.send_response(code); self.cors(); self.send_header('Content-Type', 'application/json')
        self.send_header('Content-Length', str(len(raw))); self.end_headers(); self.wfile.write(raw)
    def do_OPTIONS(self):
        self.send_response(204); self.cors(); self.send_header('Content-Length', '0'); self.end_headers()
    def do_GET(self):
        self.send({"status": "VIDA fake up"})
    def ok(self, b):
        return self.send({"success": True, "access_token": jwt(b.get('userId'), b.get('facilityGroupId'), b.get('facilityId')),
                          "refresh_token": "fake-refresh", "expiry_date": "2026-12-31T00:00:00+03:00"})
    def do_POST(self):
        b = json.loads(self.rfile.read(int(self.headers.get('Content-Length', 0))) or b'{}')
        if self.path.endswith('/VerifyOtp'):
            if b.get('otp') == '123456' and b.get('otpToken') == 'step1-token': return self.ok(b)
            return self.send({"success": False, "message": "Invalid OTP"})
        if 'userId' not in b: return self.send({"success": False, "message": "userId is required"}, 400)
        if b.get('password') != 'ok': return self.send({"success": False, "message": "Invalid user ID or password"})
        if b.get('userId') == 5005:
            return self.send({"success": False, "isOtpRequired": True, "message": "OTP sent to 05******12", "otpToken": "step1-token"})
        return self.ok(b)
    def log_message(self, fmt, *a): sys.stderr.write("fake-vida " + (fmt % a) + "\n")

HTTPServer(('0.0.0.0', int(sys.argv[1]) if len(sys.argv) > 1 else 8061), H).serve_forever()
