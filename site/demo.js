// The working pop-ups on the page. Every app, device and song in them is made up.
{
  const vi = document.documentElement.lang === "vi";
  const say = (en, viet) => (vi ? viet : en);
  const $ = (s, root = document) => root.querySelector(s);
  const icon = (el, name) => $("use", el).setAttribute("href", "#i-" + name);
  const time = (s) => `${Math.floor(s / 60)}:${String(Math.floor(s % 60)).padStart(2, "0")}`;
  const paint = (r) => r.style.setProperty("--at", `${((r.value - r.min) / (r.max - r.min)) * 100}%`);

  // ---- Light and dark: follows the system until the visitor picks one ----
  const root = document.documentElement, night = matchMedia("(prefers-color-scheme: dark)"), theme = $("#theme");
  const isDark = () => (root.dataset.theme || (night.matches ? "dark" : "light")) === "dark";
  function showTheme() {
    icon(theme, isDark() ? "sun" : "moon");
    theme.setAttribute("aria-label", isDark() ? say("Switch to light mode", "Chuyển sang giao diện sáng") : say("Switch to dark mode", "Chuyển sang giao diện tối"));
  }
  theme.onclick = () => {
    root.dataset.theme = isDark() ? "light" : "dark";
    try { localStorage.setItem("theme", root.dataset.theme); } catch {}
    showTheme();
  };
  night.addEventListener("change", showTheme);
  showTheme();

  // ---- Volume, output device and mixer ----
  const vol = $("#vol"), mute = $("#mute");
  const devices = [{ name: say("Desk speakers", "Loa để bàn"), icon: "speakers", level: 42 }, { name: say("Wireless headphones", "Tai nghe không dây"), icon: "phones", level: 65 }, { name: say("Monitor", "Màn hình"), icon: "monitor", level: 30 }];
  let device = devices[0], muted = false;
  function volume() {
    $("#volnum").textContent = $("#echonum").textContent = vol.value; paint(vol);
    $("#echo").style.width = vol.value + "%";
    icon(mute, muted || vol.value === "0" ? "mute" : "vol");
    mute.setAttribute("aria-label", muted ? say("Unmute", "Bật tiếng") : say("Mute", "Tắt tiếng"));
    mute.parentElement.classList.toggle("muted", muted);
  }
  const setVolume = (v) => { vol.value = v; muted = false; device.level = vol.value; volume(); };
  vol.oninput = () => setVolume(vol.value);
  vol.addEventListener("wheel", (e) => { e.preventDefault(); setVolume(+vol.value + (e.deltaY < 0 ? 2 : -2)); }, { passive: false });
  mute.onclick = () => { muted = !muted; volume(); };

  const toggle = (button, panel) => { const on = button.getAttribute("aria-expanded") !== "true"; button.setAttribute("aria-expanded", on); panel.hidden = !on; };
  $("#more").onclick = (e) => toggle(e.currentTarget, $("#mixer"));
  $("#out").onclick = (e) => toggle(e.currentTarget, $("#outs"));
  // The list appears twice: folded in the mixer, and open further down. They act as one.
  $("#outs").innerHTML = $(".list").innerHTML = devices.map((d) => `<button><svg class="tick"><use href="#i-tick"/></svg><svg><use href="#i-${d.icon}"/></svg><span>${d.name}</span></button>`).join("");
  const choices = [...$("#outs").children], open = [...$(".list").children];
  function pick(d) {
    device = d; vol.value = d.level; volume();
    $("#out span").textContent = d.name; icon($("#out"), d.icon);
    [choices, open].forEach((list) => list.forEach((b, i) => b.setAttribute("aria-pressed", devices[i] === d)));
  }
  choices.forEach((b, i) => (b.onclick = () => { pick(devices[i]); toggle($("#out"), $("#outs")); $("#out").focus(); }));
  open.forEach((b, i) => (b.onclick = () => pick(devices[i])));
  pick(device);

  const apps = [[say("Music", "Nhạc"), 80, "#c2408f"], ["Game", 100, "#15803d"], [say("Voice chat", "Gọi thoại"), 62, "#c2410c"], [say("Browser", "Trình duyệt"), 45, "#1d6fd1"]];
  $("#apps").innerHTML = apps.map(([name, level, colour], i) => `<div class="app"><i style="background:${colour}" aria-hidden="true">${name[0]}</i><div><label for="app${i}">${name}</label><input id="app${i}" type="range" min="0" max="100" value="${level}"></div><span class="num">${level}</span><button class="ib" aria-label="${say("Mute", "Tắt tiếng")} ${name}" aria-pressed="false"><svg><use href="#i-vol"/></svg></button></div>`).join("");
  document.querySelectorAll(".app").forEach((row) => {
    const r = $("input", row), b = $("button", row);
    const set = (off) => { row.classList.toggle("muted", off); icon(b, off ? "mute" : "vol"); b.setAttribute("aria-pressed", off); };
    r.oninput = () => { $(".num", row).textContent = r.value; paint(r); set(r.value === "0"); };
    b.onclick = () => set(!row.classList.contains("muted"));
    paint(r);
  });

  // ---- Music ----
  const covers = [
    `<rect width="80" height="80" fill="#0e3a45"/><circle cx="40" cy="38" r="18" fill="#ffd166"/><path d="M0 52l14-12 11 8 14-12 13 10 13-9 15 13v30H0z" fill="#0b242c"/><path d="M38 52h4l27 28H11z" fill="#16505e"/><path d="M39.300 54h1.400l.6 4h-2.600zM38.500 62h3l1 6h-5zM37 72h6l1.500 8h-9z" fill="#fff"/>`,
    `<rect width="80" height="80" fill="#f4efe4"/><circle cx="29" cy="34" r="19" fill="#e4572e"/><circle cx="47" cy="44" r="19" fill="#0e3a45"/><path d="M44.500 25.200a19 19 0 0 1-13 27.600 19 19 0 0 1 13-27.600z" fill="#ffd166"/>`,
    `<rect width="80" height="80" fill="#ffd166"/><path d="M40 12c9 10 9 18 0 28-9-10-9-18 0-28zM40 68c-9-10-9-18 0-28 9 10 9 18 0 28zM12 40c10-9 18-9 28 0-10 9-18 9-28 0zM68 40c-10 9-18 9-28 0 10-9 18-9 28 0z" fill="#e4572e"/><circle cx="40" cy="40" r="7" fill="#0e3a45"/>`,
  ];
  const tracks = [["Night Drive", "Aurora Lane", 214], ["Paper Moons", "Low Tide Club", 187], ["Static Bloom", "Hana Ori", 241]];
  const seek = $("#seek"), play = $("[data-do=play]");
  let track = 0, playing = true;
  const place = (at) => { seek.value = at; $("#pos").textContent = time(seek.value); paint(seek); };
  function load(step, at = 0) {
    track = (track + step + tracks.length) % tracks.length;
    const [title, artist, length] = tracks[track];
    $("#title").textContent = title; $("#artist").textContent = artist; $("#cover").innerHTML = covers[track];
    seek.max = length; $("#len").textContent = time(length); place(at);
  }
  play.onclick = () => { playing = !playing; icon(play, playing ? "pause" : "play"); play.setAttribute("aria-label", playing ? say("Pause", "Tạm dừng") : say("Play", "Phát")); };
  $("[data-do=next]").onclick = () => load(1);
  $("[data-do=prev]").onclick = () => load(-1);
  seek.oninput = () => place(seek.value);
  document.querySelectorAll(".tog").forEach((b) => (b.onclick = () => b.setAttribute("aria-pressed", b.getAttribute("aria-pressed") !== "true")));
  load(0, 84);
  setInterval(() => { if (playing && !seek.matches(":active")) +seek.value >= +seek.max ? load(1) : place(+seek.value + 1); }, 1000);

  // ---- The visitor's own Caps Lock key ----
  addEventListener("keyup", (e) => { if (e.key === "CapsLock") $("#caps").textContent = say("Caps Lock is ", "Caps Lock đang ") + (e.getModifierState("CapsLock") ? say("on", "bật") : say("off", "tắt")); });
}
