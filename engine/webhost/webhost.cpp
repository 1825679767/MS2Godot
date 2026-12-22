// ms2-webhost: the in-client page renderer (COffscreenWebBrowser in the original client) as a small program of its own, so that
// Chromium runs only while a browser window of the game is open (CEF can be started once per process and never again after
// it shuts down; a separate process starts with the first window and ends with the last one).
//
// The game (game/ui/WebHost.cs) starts it, writes commands to its stdin and reads events from its stdout, one tab-separated
// line each. Pixels go through one shared file per browser (see FrameHeader). It is built against the official CEF binary
// distribution (engine/webhost/build.sh); libcef itself is never part of this repository or of a release: the player's
// setup script (engine/webhost/setup-webview.sh) fetches the pinned build (cef-pin.txt).
//
// Commands (game -> host):
//   header <id> <name> <value>      a request header for the pages of browser <id> (before open)
//   token <id> <value>              X-ms2-token: sent on the first request after the open only
//   open <id> <maxw> <maxh> <w> <h> <frame file> <url>
//   go <id> <url>                   the game allows <url> and the browser goes there (http, https or about:blank only)
//   cmd <id> <1 forward|2 back|3 reload>
//   show <id> <0|1>    size <id> <w> <h>    focus <id> <0|1>
//   mouse <id> <x> <y> <mods>       leave <id> <x> <y> <mods>
//   button <id> <x> <y> <0 left|1 middle|2 right> <up 0|1> <clicks> <mods>
//   wheel <id> <x> <y> <dx> <dy> <mods>
//   key <id> <0 down|1 up|2 char> <windows key code> <character> <mods>
//   close <id>    quit
// Events (host -> game):
//   ready | nosandbox | nav <id> <url> | blocked <id> <url> <gesture 0|1> | popup <id> <url> <gesture 0|1>
//   loaded <id> <url> | cursor <id> <type>
//   edit <id> <0|1> | crashed <id> | closed <id> | error <id> <what> | bye (after quit, the last line)
// "nav" is an allowed page the browser goes to (m_onNavigate), "blocked" one it did not go to (the game opens it here with
// "go" when its allow list takes it, else in the system browser), "popup" a new window the page asked for. The gesture flag
// says the player clicked for it: the game opens the system browser only then. "edit" says whether an editable node of the
// page has the focus (the game's hotkeys stay off while it has).
//
// The sandbox stays on: Chromium's namespace sandbox needs unprivileged user namespaces. Without them the host says
// "nosandbox" and ends; the game then keeps every page in the system browser. It never runs a setuid helper and never
// passes --no-sandbox.
//
// Placement: the executable runs from the CEF folder the setup script made (libcef.so, icudtl.dat, v8_context_snapshot.bin,
// the .pak files and locales/ side by side), started with that folder as its working folder and in LD_LIBRARY_PATH; Chromium
// finds its data files next to the executable and starts its own child processes from the same file. The game copies the
// host it ships (webview/ms2-webhost) there when the copy differs.

#include <algorithm>
#include <atomic>
#include <cctype>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <iostream>
#include <map>
#include <mutex>
#include <set>
#include <sstream>
#include <string>
#include <thread>
#include <vector>

#include <fcntl.h>
#include <sched.h>
#include <sys/mman.h>
#include <sys/stat.h>
#include <sys/wait.h>
#include <unistd.h>

#include "include/base/cef_callback.h"
#include "include/cef_app.h"
#include "include/cef_browser.h"
#include "include/cef_client.h"
#include "include/cef_dom.h"
#include "include/cef_parser.h"
#include "include/cef_process_message.h"
#include "include/cef_render_process_handler.h"
#include "include/wrapper/cef_closure_task.h"
#include "include/wrapper/cef_helpers.h"

namespace {

// The shared frame file: this header, then maxw * maxh RGBA pixels (row stride = width * 4). The host writes a frame only
// when the game has taken the last one (consumed == published), then publishes it; the game copies it and sets consumed.
struct FrameHeader {
    uint32_t magic;               // 'MS2W'
    std::atomic<uint32_t> published;
    std::atomic<uint32_t> consumed;
    uint32_t width, height;
    uint32_t reserved[11];
};
static_assert(sizeof(FrameHeader) == 64, "the game reads the pixels at offset 64");
constexpr uint32_t Magic = 0x5732534d;

std::mutex g_emit;

void Emit(const std::string& line) {
    std::lock_guard<std::mutex> g(g_emit);
    std::fwrite(line.data(), 1, line.size(), stdout);
    std::fputc('\n', stdout);
    std::fflush(stdout);
}

std::vector<std::string> Split(const std::string& line) {
    std::vector<std::string> f;
    size_t a = 0;
    for (;;) {
        size_t b = line.find('\t', a);
        f.push_back(line.substr(a, b == std::string::npos ? std::string::npos : b - a));
        if (b == std::string::npos) return f;
        a = b + 1;
    }
}

int ToInt(const std::string& s) { return static_cast<int>(std::strtol(s.c_str(), nullptr, 10)); }

// the url as Chromium writes it (lowercased host, "/" path when empty, ...): the form OnBeforeBrowse sees
std::string Canonical(const std::string& url) {
    CefURLParts p;
    return CefParseURL(url, p) ? CefString(&p.spec).ToString() : url;
}

// scheme://host:port of a url, lowercased; empty when it has none
std::string Origin(const std::string& url) {
    CefURLParts p;
    if (!CefParseURL(url, p)) return {};
    std::string scheme = CefString(&p.scheme).ToString(), host = CefString(&p.host).ToString(), port = CefString(&p.port).ToString();
    if (host.empty()) return {};
    std::string o = scheme + "://" + host + (port.empty() ? "" : ":" + port);
    for (char& c : o) c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
    return o;
}

// an address a page window may show: http, https or the empty page (never file:, data:, javascript:, chrome:, ...)
bool WebScheme(const std::string& url) {
    if (url == "about:blank") return true;
    CefURLParts p;
    if (!CefParseURL(url, p)) return false;
    std::string scheme = CefString(&p.scheme).ToString();
    for (char& c : scheme) c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
    return scheme == "http" || scheme == "https";
}

// Chromium's namespace sandbox: a child that can make a user namespace and, inside it, pid and network namespaces.
bool SandboxAvailable() {
    pid_t pid = fork();
    if (pid < 0) return false;
    if (pid == 0) {
        if (unshare(CLONE_NEWUSER) != 0) _exit(1);
        if (unshare(CLONE_NEWPID | CLONE_NEWNET) != 0) _exit(2);
        _exit(0);
    }
    int status = 0;
    if (waitpid(pid, &status, 0) != pid) return false;
    return WIFEXITED(status) && WEXITSTATUS(status) == 0;
}

class Host;
Host* g_host = nullptr;

struct Page {
    int id = -1;
    CefRefPtr<CefBrowser> browser;
    int maxw = 0, maxh = 0, w = 0, h = 0;
    FrameHeader* frame = nullptr;
    size_t frameBytes = 0;
    std::vector<uint8_t> view;      // the last painted view, BGRA as CEF paints it, viewW x viewH
    int viewW = 0, viewH = 0;
    std::vector<uint8_t> popup;     // an open select box's list (PET_POPUP), BGRA, at popupRect
    CefRect popupRect;
    bool popupShow = false;
    std::vector<uint8_t> latest;    // the frame for the game: the view with the popup over it, RGBA, latestW x latestH
    int latestW = 0, latestH = 0;
    bool pending = false;           // painted but not yet in the shared file
    std::map<std::string, std::string> headers;
    std::string token;              // cleared by the first request
    std::set<std::string> allowedUrls, allowedOrigins;
    // what the game asked for while CEF still made the browser: CreateBrowser posts the making as a task of its own
    // (CefBrowserHost::CreateBrowser, "Always execute asynchronously"), so the commands sent right behind "open" come first
    std::string pendingUrl;         // the last "go"
    bool shown = true;
    int focus = -1;                 // the last "focus", -1 none (a new page starts with the focus) or a later focus or go
    std::string lastNav;            // the last address reported with nav
    bool editing = false;           // an editable node has the focus (the last "edit" sent)
    bool creating = false;          // CreateBrowser asked, OnAfterCreated not yet: one browser per page id
};

constexpr char EditMessage[] = "ms2-edit";

class Client : public CefClient,
               public CefRenderHandler,
               public CefLifeSpanHandler,
               public CefRequestHandler,
               public CefResourceRequestHandler,
               public CefDisplayHandler,
               public CefFocusHandler,
               public CefLoadHandler {
public:
    explicit Client(int id) : id_(id) {}
    CefRefPtr<CefRenderHandler> GetRenderHandler() override { return this; }
    CefRefPtr<CefLifeSpanHandler> GetLifeSpanHandler() override { return this; }
    CefRefPtr<CefRequestHandler> GetRequestHandler() override { return this; }
    CefRefPtr<CefDisplayHandler> GetDisplayHandler() override { return this; }
    CefRefPtr<CefLoadHandler> GetLoadHandler() override { return this; }
    CefRefPtr<CefFocusHandler> GetFocusHandler() override { return this; }

    void GetViewRect(CefRefPtr<CefBrowser>, CefRect& rect) override;
    void OnPaint(CefRefPtr<CefBrowser>, PaintElementType type, const RectList&, const void* buffer, int width, int height) override;
    void OnPopupShow(CefRefPtr<CefBrowser>, bool show) override;
    void OnPopupSize(CefRefPtr<CefBrowser>, const CefRect& rect) override;
    void OnAfterCreated(CefRefPtr<CefBrowser> browser) override;
    void OnBeforeClose(CefRefPtr<CefBrowser> browser) override;
    bool OnBeforePopup(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, int, const CefString& target_url, const CefString&,
                       CefLifeSpanHandler::WindowOpenDisposition, bool user_gesture, const CefPopupFeatures&, CefWindowInfo&,
                       CefRefPtr<CefClient>&, CefBrowserSettings&, CefRefPtr<CefDictionaryValue>&, bool*) override {
        Emit("popup\t" + std::to_string(id_) + "\t" + target_url.ToString() + (user_gesture ? "\t1" : "\t0"));
        return true;  // the game opens it (in a page window when allowed, else in the system browser)
    }
    bool OnBeforeBrowse(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame> frame, CefRefPtr<CefRequest> request, bool user_gesture,
                        bool is_redirect) override;
    CefRefPtr<CefResourceRequestHandler> GetResourceRequestHandler(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, CefRefPtr<CefRequest>,
                                                                   bool, bool, const CefString&, bool&) override { return this; }
    ReturnValue OnBeforeResourceLoad(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, CefRefPtr<CefRequest> request,
                                     CefRefPtr<CefCallback>) override;
    bool OnCursorChange(CefRefPtr<CefBrowser>, CefCursorHandle, cef_cursor_type_t type, const CefCursorInfo&) override {
        Emit("cursor\t" + std::to_string(id_) + "\t" + std::to_string(static_cast<int>(type)));
        return true;
    }
    // Back and forward can restore a page from the history cache without OnBeforeBrowse; the address change still
    // reports it, so the game's m_onNavigate sees every page the window shows.
    void OnAddressChange(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame> frame, const CefString& url) override;
    void OnLoadEnd(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame> frame, int) override {
        if (frame->IsMain()) Emit("loaded\t" + std::to_string(id_) + "\t" + frame->GetURL().ToString());
    }
    bool OnSetFocus(CefRefPtr<CefBrowser>, FocusSource source) override;
    void OnRenderProcessTerminated(CefRefPtr<CefBrowser>, TerminationStatus, int, const CefString&) override;
    bool OnProcessMessageReceived(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, CefProcessId source,
                                  CefRefPtr<CefProcessMessage> message) override;

private:
    int id_;
    IMPLEMENT_REFCOUNTING(Client);
};

class Host {
public:
    std::map<int, Page> pages;
    bool quitting = false;

    Page* Find(int id) {
        auto it = pages.find(id);
        return it == pages.end() ? nullptr : &it->second;
    }

    void Allow(Page& p, const std::string& url) {
        if (!WebScheme(url) || url == "about:blank") return;
        p.allowedUrls.insert(Canonical(url));
        std::string o = Origin(url);
        if (!o.empty()) p.allowedOrigins.insert(o);
    }

    // copies the latest frame into the shared file when the game has taken the previous one, else tries again shortly
    void Flush(int id) {
        Page* p = Find(id);
        if (!p || !p->pending || !p->frame) return;
        FrameHeader* f = p->frame;
        uint32_t pub = f->published.load(std::memory_order_acquire);
        if (f->consumed.load(std::memory_order_acquire) != pub) {
            CefPostDelayedTask(TID_UI, base::BindOnce(&Host::FlushTask, id), 4);
            return;
        }
        uint8_t* dst = reinterpret_cast<uint8_t*>(f) + sizeof(FrameHeader);
        std::memcpy(dst, p->latest.data(), static_cast<size_t>(p->latestW) * p->latestH * 4);
        f->width = static_cast<uint32_t>(p->latestW);
        f->height = static_cast<uint32_t>(p->latestH);
        f->published.store(pub + 1, std::memory_order_release);
        p->pending = false;
    }
    static void FlushTask(int id) { if (g_host) g_host->Flush(id); }

    // COffscreenWebBrowser::OnPaint: the view, or an open select box's list kept apart and drawn over the view
    // (UpdateTexture's CopyBrowserPixels of m_pPopupPixels at m_rcPopup)
    void Paint(int id, bool popup, const void* buffer, int width, int height) {
        Page* p = Find(id);
        if (!p || !p->frame) return;
        const uint8_t* src = static_cast<const uint8_t*>(buffer);
        size_t bytes = static_cast<size_t>(width) * height * 4;
        if (popup) {
            if (width != p->popupRect.width || height != p->popupRect.height) return;
            p->popup.assign(src, src + bytes);
        } else {
            p->view.assign(src, src + bytes);
            p->viewW = width;
            p->viewH = height;
        }
        Compose(*p);
        Flush(id);
    }

    void Compose(Page& p) {
        int width = std::min(p.viewW, p.maxw), height = std::min(p.viewH, p.maxh);
        if (width <= 0 || height <= 0) return;
        p.latest.resize(static_cast<size_t>(width) * height * 4);
        // CEF paints BGRA; the game's texture is RGBA
        for (int y = 0; y < height; ++y) {
            const uint8_t* src = p.view.data() + static_cast<size_t>(y) * p.viewW * 4;
            uint8_t* dst = p.latest.data() + static_cast<size_t>(y) * width * 4;
            for (int x = 0; x < width; ++x, src += 4, dst += 4) {
                dst[0] = src[2]; dst[1] = src[1]; dst[2] = src[0]; dst[3] = src[3];
            }
        }
        const CefRect& r = p.popupRect;
        if (p.popupShow && !p.popup.empty() && static_cast<size_t>(r.width) * r.height * 4 == p.popup.size()) {
            for (int y = std::max(0, -r.y); y < r.height && r.y + y < height; ++y) {
                for (int x = std::max(0, -r.x); x < r.width && r.x + x < width; ++x) {
                    const uint8_t* src = p.popup.data() + (static_cast<size_t>(y) * r.width + x) * 4;
                    uint8_t* dst = p.latest.data() + (static_cast<size_t>(r.y + y) * width + (r.x + x)) * 4;
                    dst[0] = src[2]; dst[1] = src[1]; dst[2] = src[0]; dst[3] = src[3];
                }
            }
        }
        p.latestW = width;
        p.latestH = height;
        p.pending = true;
    }

    void PopupShow(int id, bool show) {
        Page* p = Find(id);
        if (!p) return;
        p->popupShow = show;
        if (!show) {
            p->popupRect = CefRect();
            p->popup.clear();
            if (p->browser) p->browser->GetHost()->Invalidate(PET_VIEW);
        }
    }

    // the page's renderer says whether an editable node has the focus
    void Edit(int id, bool editing) {
        Page* p = Find(id);
        if (!p || p->editing == editing) return;
        p->editing = editing;
        Emit("edit\t" + std::to_string(id) + (editing ? "\t1" : "\t0"));
    }

    void PopupSize(int id, const CefRect& rect) {
        if (Page* p = Find(id)) p->popupRect = rect;
    }

    void Open(const std::vector<std::string>& f) {
        if (f.size() < 8) return;
        int id = ToInt(f[1]);
        Page& p = pages[id];
        if (p.browser || p.creating) return;
        p.id = id;
        p.maxw = std::max(1, ToInt(f[2]));
        p.maxh = std::max(1, ToInt(f[3]));
        p.w = std::clamp(ToInt(f[4]), 1, p.maxw);
        p.h = std::clamp(ToInt(f[5]), 1, p.maxh);
        p.frameBytes = sizeof(FrameHeader) + static_cast<size_t>(p.maxw) * p.maxh * 4;
        int fd = ::open(f[6].c_str(), O_RDWR | O_CLOEXEC);
        if (fd >= 0) {
            struct stat st {};
            if (fstat(fd, &st) == 0 && static_cast<size_t>(st.st_size) >= p.frameBytes) {
                void* m = mmap(nullptr, p.frameBytes, PROT_READ | PROT_WRITE, MAP_SHARED, fd, 0);
                if (m != MAP_FAILED) p.frame = static_cast<FrameHeader*>(m);
            }
            ::close(fd);
        }
        if (!p.frame || p.frame->magic != Magic) {
            if (p.frame) munmap(p.frame, p.frameBytes);   // not ours: a later open maps it again
            p.frame = nullptr;
            Emit("error\t" + f[1] + "\tframe file");
            return;
        }
        std::string url = WebScheme(f[7]) ? f[7] : "about:blank";
        Allow(p, url);
        CefWindowInfo wi;
        wi.SetAsWindowless(0);
        CefBrowserSettings bs;
        bs.windowless_frame_rate = 30;
        bs.background_color = CefColorSetARGB(255, 255, 255, 255);
        p.creating = CefBrowserHost::CreateBrowser(wi, new Client(id), url, bs, nullptr, nullptr);
        if (!p.creating) Emit("error\t" + f[1] + "\tbrowser");
    }

    void Go(const std::vector<std::string>& f) {
        Page* p = f.size() >= 3 ? Find(ToInt(f[1])) : nullptr;
        if (!p || !WebScheme(f[2])) return;
        Allow(*p, f[2]);
        if (!p->browser) { p->pendingUrl = f[2]; return; }
        p->focus = -1;
        p->browser->GetMainFrame()->LoadURL(f[2]);
    }

    void Close(int id) {
        Page* p = Find(id);
        if (!p) return;
        if (p->browser) p->browser->GetHost()->CloseBrowser(true);
        else Forget(id);
    }

    void Forget(int id) {
        Page* p = Find(id);
        if (!p) return;
        if (p->frame) munmap(p->frame, p->frameBytes);
        pages.erase(id);
        Emit("closed\t" + std::to_string(id));
        if (quitting && pages.empty()) CefQuitMessageLoop();
    }

    void Quit() {
        quitting = true;
        if (pages.empty()) { CefQuitMessageLoop(); return; }
        std::vector<int> ids;
        for (auto& [id, p] : pages) ids.push_back(id);
        for (int id : ids) Close(id);
    }

    static CefMouseEvent Mouse(const std::vector<std::string>& f, size_t x, size_t mods) {
        CefMouseEvent e;
        e.x = ToInt(f[x]);
        e.y = ToInt(f[x + 1]);
        e.modifiers = static_cast<uint32_t>(ToInt(f[mods]));
        return e;
    }

    static void SetSize(Page& p, const std::vector<std::string>& f) {
        p.w = std::clamp(ToInt(f[2]), 1, p.maxw);
        p.h = std::clamp(ToInt(f[3]), 1, p.maxh);
    }

    // a command for a page whose browser is still being made: its state counts once the browser is there (Created); mouse,
    // keys and back/forward/reload have no page to go to yet
    static void Keep(Page& p, const std::vector<std::string>& f) {
        if (!p.creating) return;
        if (f[0] == "size" && f.size() >= 4) SetSize(p, f);
        else if (f[0] == "show" && f.size() >= 3) p.shown = f[2] == "1";
        else if (f[0] == "focus" && f.size() >= 3) p.focus = f[2] == "1";
    }

    void Created(Page& p, CefRefPtr<CefBrowser> browser) {
        p.creating = false;
        p.browser = browser;
        CefRefPtr<CefBrowserHost> h = browser->GetHost();
        h->WasResized();   // GetViewRect gives the size the page has now
        if (!p.shown) h->WasHidden(true);
        if (p.focus >= 0) h->SetFocus(p.focus == 1);
        if (!p.pendingUrl.empty()) browser->GetMainFrame()->LoadURL(p.pendingUrl);
        p.pendingUrl.clear();
    }

    void Command(const std::string& line) {
        auto f = Split(line);
        const std::string& c = f[0];
        if (c == "quit") { Quit(); return; }
        if (f.size() < 2) return;
        int id = ToInt(f[1]);
        if (c == "open") { Open(f); return; }
        if (c == "header" && f.size() >= 4) { pages[id].headers[f[2]] = f[3]; return; }
        if (c == "token" && f.size() >= 3) { pages[id].token = f[2]; return; }
        if (c == "go") { Go(f); return; }
        if (c == "close") { Close(id); return; }
        Page* p = Find(id);
        if (!p) return;
        if (!p->browser) { Keep(*p, f); return; }
        CefRefPtr<CefBrowserHost> h = p->browser->GetHost();
        if (c == "cmd" && f.size() >= 3) {
            int k = ToInt(f[2]);
            if (k == 1) p->browser->GoForward();
            else if (k == 2) p->browser->GoBack();
            else if (k == 3) p->browser->Reload();
        } else if (c == "show" && f.size() >= 3) {
            h->WasHidden(f[2] != "1");
        } else if (c == "size" && f.size() >= 4) {
            SetSize(*p, f);
            h->WasResized();
        } else if (c == "focus" && f.size() >= 3) {
            p->focus = -1;
            h->SetFocus(f[2] == "1");
        } else if ((c == "mouse" || c == "leave") && f.size() >= 5) {
            h->SendMouseMoveEvent(Mouse(f, 2, 4), c == "leave");
        } else if (c == "button" && f.size() >= 8) {
            int b = ToInt(f[4]);
            auto type = b == 1 ? MBT_MIDDLE : b == 2 ? MBT_RIGHT : MBT_LEFT;
            h->SendMouseClickEvent(Mouse(f, 2, 7), type, f[5] == "1", std::max(1, ToInt(f[6])));
        } else if (c == "wheel" && f.size() >= 7) {
            h->SendMouseWheelEvent(Mouse(f, 2, 6), ToInt(f[4]), ToInt(f[5]));
        } else if (c == "key" && f.size() >= 6) {
            CefKeyEvent e;
            int t = ToInt(f[2]);
            e.type = t == 1 ? KEYEVENT_KEYUP : t == 2 ? KEYEVENT_CHAR : KEYEVENT_RAWKEYDOWN;
            e.windows_key_code = ToInt(f[3]);
            e.character = e.unmodified_character = static_cast<char16_t>(ToInt(f[4]));
            e.modifiers = static_cast<uint32_t>(ToInt(f[5]));
            h->SendKeyEvent(e);
        }
    }
    static void CommandTask(std::string line) { if (g_host) g_host->Command(line); }
};

void Client::GetViewRect(CefRefPtr<CefBrowser>, CefRect& rect) {
    Page* p = g_host->Find(id_);
    rect = CefRect(0, 0, p ? p->w : 1, p ? p->h : 1);
}

void Client::OnPaint(CefRefPtr<CefBrowser>, PaintElementType type, const RectList&, const void* buffer, int width, int height) {
    g_host->Paint(id_, type == PET_POPUP, buffer, width, height);
}

void Client::OnPopupShow(CefRefPtr<CefBrowser>, bool show) { g_host->PopupShow(id_, show); }

void Client::OnPopupSize(CefRefPtr<CefBrowser>, const CefRect& rect) { g_host->PopupSize(id_, rect); }

void Client::OnAfterCreated(CefRefPtr<CefBrowser> browser) {
    Page* p = g_host->Find(id_);
    if (!p) { browser->GetHost()->CloseBrowser(true); return; }   // closed while it was made
    g_host->Created(*p, browser);
}

// CEF gives a page the focus with every address it is told to load, the first one after OnAfterCreated too; the focus the
// game took back before that stays away. Later addresses take it as they always did.
bool Client::OnSetFocus(CefRefPtr<CefBrowser>, FocusSource source) {
    Page* p = g_host->Find(id_);
    return p && p->focus == 0 && source == FOCUS_SOURCE_NAVIGATION;
}

void Client::OnBeforeClose(CefRefPtr<CefBrowser>) { g_host->Forget(id_); }

void Client::OnRenderProcessTerminated(CefRefPtr<CefBrowser>, TerminationStatus, int, const CefString&) {
    if (Page* p = g_host->Find(id_)) p->editing = false;   // the game drops the page's text focus with the crash
    Emit("crashed\t" + std::to_string(id_));
}

bool Client::OnProcessMessageReceived(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, CefProcessId source,
                                      CefRefPtr<CefProcessMessage> message) {
    if (source != PID_RENDERER || message->GetName() != EditMessage) return false;
    g_host->Edit(id_, message->GetArgumentList()->GetBool(0));
    return true;
}

void Client::OnAddressChange(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame> frame, const CefString& url) {
    Page* p = g_host->Find(id_);
    if (!p || !frame->IsMain() || url.ToString() == p->lastNav) return;
    p->lastNav = url.ToString();
    Emit("nav\t" + std::to_string(id_) + "\t" + p->lastNav);
}

// The client's OnBeforeBrowse route: a page window stays on addresses the game allowed (the server's allow list) and reports
// each one (m_onNavigate); any other main-frame navigation is cancelled and handed to the game, which opens it here (go)
// or in the system browser. A frame inside the page loads only from a server an allowed page came from; any other is
// cancelled (only allow-listed servers draw in the window).
bool Client::OnBeforeBrowse(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame> frame, CefRefPtr<CefRequest> request, bool user_gesture,
                            bool is_redirect) {
    Page* p = g_host->Find(id_);
    std::string url = request->GetURL().ToString();
    if (!p || url == "about:blank") return false;
    if (!frame->IsMain()) return url.rfind("about:", 0) != 0 && !p->allowedOrigins.count(Origin(url));
    if (p->allowedUrls.count(Canonical(url)) || (is_redirect && p->allowedOrigins.count(Origin(url)))) {
        p->lastNav = url;
        Emit("nav\t" + std::to_string(id_) + "\t" + url);
        return false;
    }
    Emit("blocked\t" + std::to_string(id_) + "\t" + url + (user_gesture ? "\t1" : "\t0"));
    return true;
}

// COffscreenWebBrowser::OnBeforeResourceLoad: the game's X-ms2-* headers, on requests to the allowed pages' servers only;
// the token goes on the first such request and is then cleared.
CefResourceRequestHandler::ReturnValue Client::OnBeforeResourceLoad(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>,
                                                                    CefRefPtr<CefRequest> request, CefRefPtr<CefCallback>) {
    Page* p = g_host->Find(id_);
    if (!p || !p->allowedOrigins.count(Origin(request->GetURL().ToString()))) return RV_CONTINUE;
    for (auto& [name, value] : p->headers) request->SetHeaderByName(name, value, true);
    if (!p->token.empty()) {
        request->SetHeaderByName("X-ms2-token", p->token, true);
        p->token.clear();
    }
    return RV_CONTINUE;
}

class App : public CefApp, public CefBrowserProcessHandler, public CefRenderProcessHandler {
public:
    CefRefPtr<CefBrowserProcessHandler> GetBrowserProcessHandler() override { return this; }
    CefRefPtr<CefRenderProcessHandler> GetRenderProcessHandler() override { return this; }
    // CCefMS2ClientApp::OnFocusedNodeChanged (@0x140cc03f0), in the page's renderer process: whether an editable node has the
    // focus (`node && node->IsEditable()`, the client's ImeRequest), told to the browser process
    void OnFocusedNodeChanged(CefRefPtr<CefBrowser> browser, CefRefPtr<CefFrame> frame, CefRefPtr<CefDOMNode> node) override {
        CefRefPtr<CefFrame> to = frame ? frame : browser->GetMainFrame();
        if (!to) return;
        CefRefPtr<CefProcessMessage> m = CefProcessMessage::Create(EditMessage);
        m->GetArgumentList()->SetBool(0, node && node->IsEditable());
        to->SendProcessMessage(PID_BROWSER, m);
    }
    void OnBeforeCommandLineProcessing(const CefString& process_type, CefRefPtr<CefCommandLine> cl) override {
        if (!process_type.empty()) return;
        // pages draw in software into the shared file: no GPU process, no display connection
        cl->AppendSwitch("disable-gpu");
        cl->AppendSwitch("disable-gpu-compositing");
        cl->AppendSwitchWithValue("ozone-platform", "headless");
        // no keyring or session bus: nothing here stores passwords
        cl->AppendSwitchWithValue("password-store", "basic");
        cl->AppendSwitch("use-mock-keychain");
        cl->AppendSwitch("disable-component-update");
        cl->AppendSwitch("no-first-run");
    }
    void OnContextInitialized() override { Emit("ready"); }

private:
    IMPLEMENT_REFCOUNTING(App);
};

std::string Arg(int argc, char** argv, const char* name) {
    std::string prefix = std::string("--") + name + "=";
    for (int i = 1; i < argc; ++i)
        if (std::strncmp(argv[i], prefix.c_str(), prefix.size()) == 0) return argv[i] + prefix.size();
    return {};
}

std::string SelfPath() {
    char buf[4096];
    ssize_t n = readlink("/proc/self/exe", buf, sizeof(buf) - 1);
    return n > 0 ? std::string(buf, static_cast<size_t>(n)) : std::string();
}

// The browser process: everything after CefExecuteProcess, out of main's frame (see main).
__attribute__((noinline)) int RunBrowser(int argc, char** argv, const CefMainArgs& args, CefRefPtr<App> app) {
    std::string cefDir = Arg(argc, argv, "cef-dir"), cacheDir = Arg(argc, argv, "cache-dir");
    if (cefDir.empty() || cacheDir.empty()) {
        std::fprintf(stderr, "ms2-webhost: needs --cef-dir=<dir> --cache-dir=<dir> [--log-file=<file>] [--lang=<locale>]\n");
        return 2;
    }
    if (!SandboxAvailable()) {
        Emit("nosandbox");
        return 3;
    }

    CefSettings s;
    s.no_sandbox = false;
    s.windowless_rendering_enabled = true;
    s.multi_threaded_message_loop = false;
    s.persist_session_cookies = false;
    std::string log = Arg(argc, argv, "log-file"), lang = Arg(argc, argv, "lang");
    // Chromium logs warnings and errors into the file the game names (the game always names one: logs/webview.log in its
    // user folder, the previous run's kept beside it); without --log-file it logs nothing
    s.log_severity = log.empty() ? LOGSEVERITY_DISABLE : LOGSEVERITY_WARNING;
    s.background_color = CefColorSetARGB(255, 255, 255, 255);
    CefString(&s.browser_subprocess_path) = SelfPath();
    CefString(&s.resources_dir_path) = cefDir;
    CefString(&s.locales_dir_path) = cefDir + "/locales";
    CefString(&s.root_cache_path) = cacheDir;
    CefString(&s.cache_path) = cacheDir + "/default";
    if (!log.empty()) CefString(&s.log_file) = log;
    if (!lang.empty()) CefString(&s.locale) = lang;

    Host host;
    g_host = &host;
    if (!CefInitialize(args, s, app, nullptr)) return CefGetExitCode();

    // stdin: one command per line, run on the UI thread; end of input = quit
    std::thread reader([] {
        std::string line;
        while (std::getline(std::cin, line)) {
            if (!line.empty() && line.back() == '\r') line.pop_back();
            if (!line.empty()) CefPostTask(TID_UI, base::BindOnce(&Host::CommandTask, line));
        }
        CefPostTask(TID_UI, base::BindOnce(&Host::CommandTask, std::string("quit")));
    });
    reader.detach();

    CefRunMessageLoop();
    g_host = nullptr;
    CefShutdown();
    Emit("bye");
    // the stdin reader may still sit in a read: end here, without waiting for it or running exit handlers
    std::_Exit(0);
}

}  // namespace

// Chromium's zygote gives each sandboxed child it forks a new stack canary while main's frame is still on the stack, so main
// must not carry a stack guard (no strings or arrays here; the browser process runs in RunBrowser).
__attribute__((no_stack_protector)) int main(int argc, char** argv) {
    CefMainArgs args(argc, argv);
    CefRefPtr<App> app = new App();
    int code = CefExecuteProcess(args, app, nullptr);
    if (code >= 0) return code;  // a Chromium child process (renderer, utility, zygote)
    return RunBrowser(argc, argv, args, app);
}
