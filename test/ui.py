"""Drives the interface in a browser, connected to the real app with a simulated DAC (Tests.exe --ui).

    python test/ui.py <Tests.exe> [folder for screenshots] [test ...]
"""

import functools
import http.server
import json
import os
import pathlib
import queue
import subprocess
import sys
import tempfile
import threading
import time
import wave

import parts
from playwright.sync_api import sync_playwright

UI = pathlib.Path(__file__).resolve().parent.parent / 'ui'

# What WebView2 gives a page to talk to its program
BRIDGE = """
window.chrome = window.chrome ?? {};
const listeners = [];
window.chrome.webview = {
  postMessage: (message) => toApp(JSON.stringify(message)),
  addEventListener: (_, listener) => listeners.push(listener),
};
window.fromApp = (message) => listeners.forEach((listener) => listener({ data: message }));
"""


class Files(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *_):
        pass


class App:
    """The page and the program behind it."""

    def __init__(self, browser, program, dac='dx1'):
        command = ([] if os.name == 'nt' else ['mono']) + [program, '--ui', dac]
        self.program = subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding='utf-8')
        self.out = queue.Queue()
        threading.Thread(target=lambda: [self.out.put(line) for line in self.program.stdout], daemon=True).start()
        self.program_said({'ready': True})
        self.server = http.server.ThreadingHTTPServer(('127.0.0.1', 0), functools.partial(Files, directory=UI))
        threading.Thread(target=self.server.serve_forever, daemon=True).start()
        self.errors = []
        self.page = page = browser.new_page(viewport={'width': 1300, 'height': 770})
        page.set_default_timeout(3000)
        page.on('pageerror', lambda e: self.errors.append(str(e)))
        page.on('console', lambda m: m.type == 'error' and self.errors.append(m.text))
        page.expose_function('toApp', self.tell)
        page.add_init_script(BRIDGE)
        page.goto(f'http://127.0.0.1:{self.server.server_port}/index.html')
        self.wait(400)

    def program_said(self, wanted):
        while json.loads(self.out.get(timeout=20)) != wanted:
            pass

    def tell(self, line):
        self.program.stdin.write(line + '\n')
        self.program.stdin.flush()

    def deliver(self):
        """Hands what the program said to the page. Returns the answer for the test, if there is one."""
        answer = None
        while not self.out.empty():
            message = json.loads(self.out.get())
            if 'test' in message:
                answer = message['test']
            elif 'idle' in message:
                self.idle = True
            elif 'notice' not in message:
                self.page.evaluate('m => fromApp(m)', message)
        return answer

    def wait(self, ms=250):
        """At least so long, and until the program is done: a slow PC takes longer."""
        end = time.time() + ms / 1000
        while time.time() < end:
            self.deliver()
            self.page.wait_for_timeout(10)
        self.idle = False
        self.tell('!idle')
        end = time.time() + 10
        while not self.idle and time.time() < end:
            self.deliver()
            self.page.wait_for_timeout(5)

    def ask(self):
        """What the program and the simulated DAC know."""
        self.wait()
        self.tell('!ask')
        for _ in range(200):
            answer = self.deliver()
            if answer:
                return answer
            self.page.wait_for_timeout(10)
        raise TimeoutError

    def do(self, action, ms=250):
        """Runs something on the page and lets the program answer."""
        action(self.page)
        self.wait(ms)

    def close(self):
        self.page.close()
        self.program.stdin.close()
        check(self.program.wait(10) == 0, "the page host closed cleanly")
        self.server.shutdown()


failed = []


def check(ok, what):
    if not ok:
        failed.append(what)
        print('FAIL ', what)


def main():
    for problem in parts.wrong(UI.parent / 'src'):
        check(False, problem)
    program = sys.argv[1]
    shots = pathlib.Path(sys.argv[2]) if len(sys.argv) > 2 else None
    if shots:
        shots.mkdir(parents=True, exist_ok=True)
    with sync_playwright() as p:
        browser = p.chromium.launch(channel='msedge' if os.name == 'nt' else None)  # Edge is what WebView2 uses
        for test in TESTS if len(sys.argv) < 4 else [globals()[name] for name in sys.argv[3:]]:
            app = App(browser, program, getattr(test, 'dac', 'dx1'))
            try:
                test(app, shots)
            except Exception as e:
                failed.append(test.__name__)
                print('FAIL ', test.__name__, type(e).__name__, str(e)[:600])
            check(not app.errors, f'{test.__name__}: no errors on the page: {app.errors}')
            app.close()
        browser.close()
    print('Interface:', 'all fine' if not failed else f'{len(failed)} failed')
    sys.exit(bool(failed))


def pages(app, shots):
    for name in ('home', 'dac', 'rules', 'hotkeys', 'eq', 'set'):
        go(app, name)
        snap(app, shots, name)
        size = app.page.evaluate('[document.documentElement.scrollWidth, document.documentElement.scrollHeight]')
        check(size == [1300, 770], f'{name} fits the window: {size}')


def snap(app, shots, name):
    if shots:
        app.page.screenshot(path=shots / f'{name}.png')


def go(app, name):
    app.do(lambda page: page.click(f'[data-page={name}]'), 50)
    app.do(lambda page: page.mouse.move(1295, 5), 300)  # off the side, which closes


def side(app, shots):
    page = app.page
    width = lambda: page.locator('nav').bounding_box()['width']
    left = lambda: page.locator('#dial').bounding_box()['x']
    page.mouse.move(700, 400)
    app.wait(300)
    before = left()
    check(width() == 64, f'the side shows only its icons: {width()}')
    check(page.inner_text('#dacRate') == '48kHz', 'and the sample rate')
    page.mouse.move(30, 300)
    app.wait(300)
    check(width() == 200 and left() == before, 'it opens under the mouse, and the page stays where it is')
    snap(app, shots, 'side')
    page.mouse.move(700, 400)
    app.wait(300)
    check(width() == 64, 'and closes again')
    app.do(lambda p: p.keyboard.press('Tab'), 300)
    check(width() == 200, 'it also opens for the keyboard')


def home(app, shots):
    page = app.page
    volume = lambda: page.eval_on_selector('#vol', 'e => (e.classList.contains("minus") ? "-" : "") + e.textContent')
    check(page.eval_on_selector('#power', 'e => e.classList.contains("on")'), 'power is lit while the DAC is on')
    app.do(lambda p: (p.focus('#dial'), p.keyboard.press('ArrowUp')))
    check(volume() == '-33', 'volume up')
    box = page.locator('#dial').bounding_box()
    middle = (box['x'] + box['width'] / 2, box['y'] + box['height'] / 2)
    app.do(lambda p: p.mouse.click(middle[0], middle[1] - 60))
    check(volume() in ('-49', '-50'), 'the dial goes to where it is clicked')
    page.mouse.move(middle[0] - 60, middle[1])
    page.mouse.down()
    page.mouse.move(middle[0], middle[1] - 60)
    page.mouse.move(middle[0] + 60, middle[1])
    page.mouse.move(middle[0] + 50, middle[1] + 50)
    page.mouse.up()
    app.wait()
    check(app.ask()['volume'] == float(volume()) > -20, 'the dial can be dragged')
    app.tell('!slow 60')  # a DAC that needs a while for each volume
    page.evaluate("window.seen = []; new MutationObserver(() => seen.push(document.querySelector('#vol').textContent)).observe(document.querySelector('#vol'), { childList: true })")
    page.mouse.move(middle[0] - 60, middle[1])
    page.mouse.down()
    for x in range(-60, 50, 4):
        page.mouse.move(middle[0] + x, middle[1] - 60)
        app.wait(15)
    page.mouse.up()
    dropped = volume()
    page.evaluate('seen.length = 0')
    app.wait(3000)
    check(volume() == dropped and set(page.evaluate('seen')) <= {dropped.strip('-')}, f"it stays where it was let go: {dropped} {page.evaluate('seen')}")
    app.tell('!slow 0')
    app.do(lambda p: p.mouse.click(middle[0], middle[1] - 60))
    for typed, wanted in [('30', '-30'), ('-41.5', '-41'), ('0.5', '-0.5'), ('abc', '-0.5'), ('200', '-99'), ('35', '-35')]:
        app.do(lambda p: (p.click('#vol'), p.keyboard.press('Control+a'), p.keyboard.type(typed), p.keyboard.press('Enter')), 500)
        check(volume() in (wanted, '-42' if typed == '-41.5' else wanted), f'volume typed as {typed}: {volume()}')
    app.do(lambda p: (p.click('#vol'), p.keyboard.press('Control+a'), p.keyboard.type('10'), p.keyboard.press('Escape')))
    check(volume() == '-35', 'Escape leaves it')
    app.do(lambda p: (p.hover('#dial'), p.mouse.wheel(0, 100)))
    app.do(lambda p: p.click('#route [data-v="2"]'))
    app.do(lambda p: p.click('#route [data-v="1"]'), 900)
    playing = lambda: sum(int(b.get_attribute('data-v')) for b in page.query_selector_all('#route .on'))
    app.do(lambda p: p.click('#route [data-v="2"]'), 700)
    check(playing() == 2, 'the only output stays on')
    check(volume() == '-40', 'headphones and their volume')
    check(page.input_value('#eqPick') == 'Headphones', 'and their EQ')
    app.do(lambda p: p.click('#input [data-v="1"]'), 700)
    check(page.is_disabled('#eqOn') and page.text_content('#apo .v') == 'Off', 'no EQ for the optical input')
    app.do(lambda p: p.click('#input [data-v="0"]'), 700)
    check(page.is_enabled('#eqOn'), 'and again for USB')
    app.do(lambda p: p.click('#gain'))
    check(page.get_attribute('#gain', 'aria-pressed') == 'true', 'gain')
    app.do(lambda p: p.click('#scene [data-v="3"]'), 1000)
    check(playing() == 4 and volume() == '-29', 'scene C3 plays through optical')
    check(page.get_attribute('#scene [data-v="3"]', 'aria-pressed') == 'true', 'and is lit')
    check(page.is_disabled('#gain'), 'no headphone gain without headphones')
    app.do(lambda p: p.click('#mute'))
    app.do(lambda p: p.click('#mic'))
    check(app.ask()['mic'] and page.eval_on_selector('#mic', 'e => e.classList.contains("on")'), 'microphone muted')
    check(page.is_disabled('#eqOn'), 'without an EQ there is nothing to turn on')
    app.do(lambda p: p.select_option('#eqPick', 'Night'))
    app.do(lambda p: p.click('#eqOn'))
    check(app.ask()['active'].startswith('# No EQ'), 'EQ off')
    app.do(lambda p: p.click('#eqOn'))
    app.tell('!turn 6 500')
    app.wait(600)
    check(volume() == '-49', "turning the DAC's knob shows at once")
    lit = lambda: page.evaluate("(() => { const c = document.querySelector('#spectrum'); return c.width ? c.getContext('2d').getImageData(0, 0, c.width, c.height).data.some((v) => v) : false; })()")
    check(not lit(), 'no spectrum without music')
    # a frame's time can be from before the sound came
    page.evaluate('() => { const next = requestAnimationFrame; window.requestAnimationFrame = (then) => next((time) => then(time - 20)); }')
    app.tell('!music on')
    app.wait(1200)
    check(lit(), 'the spectrum of what plays')
    snap(app, shots, 'music')
    go(app, 'rules')
    app.wait(300)
    opened = app.ask()['opened']
    go(app, 'home')
    app.wait(500)
    check(app.ask()['opened'] == opened + 1, 'only listened to on Home')
    app.tell('!music off')
    app.wait(2500)
    check(not lit(), 'and it fades away')
    app.tell('!plug out')
    app.wait(500)
    check(page.inner_text('#dacState') == 'Not connected' and page.get_attribute('#controls', 'inert') is not None, 'unplugged')
    snap(app, shots, 'unplugged')
    app.tell('!plug in')
    app.wait(1000)
    check(page.inner_text('#dacState') == '48kHz' and 'dim' in page.get_attribute('#meter', 'class'), 'and back; older firmware has no levels')
    app.tell('!modern')
    app.tell('!plug out')
    app.wait(500)
    app.tell('!plug in')
    app.wait(2500)  # the levels are asked for once a second
    check('dim' not in page.get_attribute('#meter', 'class'), 'newer firmware does')
    snap(app, shots, 'quiet')
    app.tell('!clip')
    # it is only shown for a moment, so it is caught when it comes
    levels = 'JSON.stringify([...document.querySelectorAll("#meter i")].map((e) => Math.round(e.style.getPropertyValue("--level") * 10)))'
    until = time.time() + 3
    while page.evaluate(levels) != '[10,8]' and time.time() < until:
        app.wait(10)
    check(time.time() < until, 'how loud each side is')
    check(page.locator('#meter .lit').all_inner_texts() == ['L'], 'and the side that clips is lit')
    snap(app, shots, 'clip')
    app.wait(1200)
    check(not page.locator('#meter .lit').count() and page.get_attribute('#meter i', 'style') == '--level: 0;', 'and ends again')
    check(app.ask()['mistakes'] == '', 'nothing wrong was sent to the DAC')


def dac_settings(app, shots):
    page = app.page
    go(app, 'dac')
    dim = lambda key: page.eval_on_selector(f'#p-dac [data-key={key}]', 'e => e.closest(".opt").classList.contains("dim")')
    check(dim('gain') and dim('link') and dim('target') and not dim('vol'), 'what does nothing is greyed out')
    playing = lambda: sum(int(b.get_attribute('data-v')) for b in page.query_selector_all('#p-dac [data-key=mask] .on'))
    play = lambda p, bit: p.click(f'#p-dac [data-key=mask] [data-v="{bit}"]')
    app.do(lambda p: play(p, 1), 700)
    check(playing() == 1 and 'At least one output must be selected' in page.inner_text('#note'), 'the only output stays on')
    app.do(lambda p: play(p, 2), 700)
    app.do(lambda p: play(p, 4), 700)
    check(not dim('gain') and not dim('link') and not dim('target'), 'and available with several outputs')
    app.do(lambda p: p.click('#p-dac [data-key=link]'))
    check(dim('target'), 'linked: the knob turns both')
    before = page.input_value('#p-dac [data-key=vol]'), page.input_value('#p-dac [data-key=optVol]')
    app.do(lambda p: p.fill('#p-dac [data-key=vol]', '-60'), 800)
    after = page.input_value('#p-dac [data-key=vol]'), page.input_value('#p-dac [data-key=optVol]')
    check(after[0] == '-60' and int(before[0]) - int(before[1]) == int(after[0]) - int(after[1]), f'linked volumes move together: {before} {after}')
    app.do(lambda p: p.click('#p-dac [data-key=fixed]'))
    check('Enable line out / optical fixed 0dB?' in page.inner_text('#dialog'), 'fixed 0 dB is asked about')
    app.do(lambda p: p.click('#dialog .main'), 700)
    check(dim('vol') and playing() == 5 and page.is_disabled('#p-dac [data-key=mask] [data-v="2"]'), 'fixed 0 dB leaves out headphones')
    app.do(lambda p: p.click('#p-dac [data-key=fixed]'), 700)
    check(not page.is_visible('#dialog') and playing() == 7 and page.is_checked('#p-dac [data-key=link]'), 'off: as before, without asking')
    app.do(lambda p: p.click('#p-dac [data-key=fixed]'), 700)
    check(not page.is_visible('#dialog') and playing() == 5, 'on again: it was only asked the first time')
    app.do(lambda p: p.click('#p-dac [data-key=fixed]'), 700)
    for key, value in (('bright', 0), ('off', 4), ('standby', 3), ('arrow', 1)):
        app.do(lambda p: p.click(f'#p-dac [data-key={key}] [data-v="{value}"]'), 30)
    app.do(lambda p: p.select_option('#p-dac [data-key=k2]', '10'))
    app.do(lambda p: p.click('#p-dac [data-key=remote]'), 700)
    check(dim('arrow') and dim('rmute'), 'the remote is off')
    check(page.get_attribute('#p-dac [data-key=off] [data-v="4"]', 'aria-pressed') == 'true', 'the screen stays on')
    app.do(lambda p: p.fill('#p-dac [data-key=bal]', '-3.5'))
    app.do(lambda p: p.fill('#p-dac [data-key=optBal]', '2'), 700)
    shown = lambda key: page.eval_on_selector(f'#p-dac [data-key={key}]', 'e => e.nextSibling.textContent')
    check((shown('bal'), shown('optBal')) == ('L 3.5dB', 'R 2.0dB'), 'balance')
    app.do(lambda p: p.fill('#p-dac [data-key=micVol]', '40'))
    check(app.ask()['micVol'] == 40 and shown('micVol') == '40%', 'microphone volume')
    ends = page.evaluate("[...document.querySelectorAll('#p-dac .col')].map((e) => [e.lastElementChild.getBoundingClientRect().bottom, e.scrollHeight - e.clientHeight])")
    check(ends[0][1] == ends[1][1] == 0 and max(ends[0][0], ends[1][0]) < 770, f'both columns fit: {ends}')
    snap(app, shots, 'dac-settings')
    app.do(lambda p: p.click('#cycle'))
    snap(app, shots, 'cycle')
    titles = page.locator('.ticks b').all_inner_texts()
    check(titles == ['Output', 'Output at LO/OPT fixed 0dB', 'Local PEQ output routing', 'PCM filter', 'Local PEQ profile', 'Recall local scene'], f'the same groups as the DAC: {titles}')
    check(page.locator('.ticks:disabled').count() == 2, 'the PEQ and its routing are greyed out while Equalizer APO is used')
    app.do(lambda p: p.click('[data-cycle=cycScene] label:nth-of-type(2) input'))
    for i in range(6):
        page.click(f'[data-cycle=cycOutput] label:nth-of-type({i + 1}) input')
    check(page.is_disabled('[data-cycle=cycOutput] label:last-of-type input'), 'the last tick is locked')
    app.do(lambda p: p.click('#dialog .main'))

    missing = page.evaluate("[...document.querySelectorAll('#p-dac .opt, #p-dac h2')].filter((e) => !e.querySelector('.info')).map((e) => e.innerText)")
    check(missing == ['Input', 'Output', 'Volume', 'Screen and power', 'Remote', 'Microphone', 'Knob'], f'every setting explains itself: {missing}')
    app.do(lambda p: p.hover('[data-info=standby]'), 300)
    check('without an input signal' in page.inner_text('#tip'), 'when the mouse is on its (i)')
    snap(app, shots, 'info')
    app.do(lambda p: p.click('[data-scene="1"]'))
    app.do(lambda p: p.click('#dialog [data-cancel]'))
    check(page.inner_text('#note') != 'Saved to local scene C1', 'a scene is only replaced after a yes')
    app.do(lambda p: p.click('[data-scene="2"]'))
    snap(app, shots, 'scene')
    app.do(lambda p: p.click('#dialog button:has-text("Save")'))
    check(page.inner_text('#note') == 'Saved to local scene C2', 'the settings are stored as a scene')
    app.do(lambda p: play(p, 2), 700)
    app.do(lambda p: play(p, 4), 700)
    go(app, 'home')
    app.do(lambda p: p.click('#scene [data-v="2"]'), 1000)
    check(page.locator('#route .on').count() == 3, 'and come back with it')
    check(app.ask()['mistakes'] == '', 'nothing wrong was sent to the DAC')


def typed_values(app, shots):
    """The numbers beside the sliders can be typed over."""
    page = app.page
    go(app, 'dac')
    number = lambda key: page.locator(f'#p-dac .slide:has([data-key={key}]) .db')
    app.do(lambda p: p.click('[data-key=mask] [data-v="4"]'), 600)
    for key, typed, wanted in [('vol', '33', '−33dB'), ('optVol', '-20', '−20dB'), ('bal', 'L 3', 'L 3.0dB'), ('bal', '2.4', 'R 2.5dB'), ('bal', '-50', 'L 9.5dB'), ('bal', '0', 'Center'), ('micVol', '55', '55%'), ('micVol', '300', '100%'), ('micVol', 'x', '100%')]:
        app.do(lambda p: (number(key).click(), p.keyboard.press('Control+a'), p.keyboard.type(typed), p.keyboard.press('Enter')), 700)
        check(number(key).inner_text() == wanted, f'{key} typed as {typed}: {number(key).inner_text()}')
    app.do(lambda p: (number('vol').click(), p.keyboard.type('5'), p.keyboard.press('Escape')))
    check(number('vol').inner_text() == '−33dB', 'Escape leaves it')
    check(app.ask()['mistakes'] == '', 'nothing wrong was sent to the DAC')


def fields(app, shots):
    """Escape undoes what is typed, one click saves it, and nothing that is no number becomes one."""
    page = app.page
    go(app, 'eq')
    app.do(lambda p: (p.click('#preampValue'), p.keyboard.type('9'), p.keyboard.press('Escape')))
    check(page.input_value('#preampValue') == '0.0' or '9' not in page.input_value('#preampValue'), 'Escape undoes it on the EQ page')
    go(app, 'rules')
    dialog = '#ruleDialog '
    volume = dialog + 'input[data-step]'
    app.do(lambda p: p.click('#rules .rule:nth-child(4) .open'))
    before = page.input_value(volume)
    app.do(lambda p: (p.click(volume), p.keyboard.type('7'), p.keyboard.press('Escape')))
    check(page.is_visible(dialog) and page.input_value(volume) == before, 'in a window too, which stays open')
    app.do(lambda p: (p.click(volume), p.keyboard.press('Control+a'), p.keyboard.type('x'), p.keyboard.press('Enter')))
    check(page.input_value(volume) == before, f'what is no number changes nothing: {page.input_value(volume)}')
    for typed, wanted in [('8', '08:00'), ('930', '09:30'), ('10 pm', '22:00'), ('25:00', '22:00')]:
        app.do(lambda p: (p.click(dialog + '[data-part=from]'), p.keyboard.press('Control+a'), p.keyboard.type(typed), p.keyboard.press('Enter')))
        check(page.input_value(dialog + '[data-part=from]') == wanted, f'{typed} is {wanted}: {page.input_value(dialog + "[data-part=from]")}')
    app.do(lambda p: (p.click(volume), p.keyboard.press('Control+a'), p.keyboard.type('41')))
    app.do(lambda p: p.click(dialog + '.main'))
    check(page.is_hidden('#ruleDialog') and app.ask()['rules'][3]['do'][0]['v'] == -41, 'one click saves what was just typed')
    app.do(lambda p: p.click('#rules .rule:nth-child(4) .open'))
    app.do(lambda p: p.keyboard.press('Escape'))
    check(page.is_hidden('#ruleDialog'), 'Escape closes the window when nothing was typed')


def eq_profiles(app, shots):
    page = app.page
    go(app, 'eq')
    check(page.input_value('#bands .band:first-child [data-field=fc]') == '62', 'opens the EQ in use')
    app.do(lambda p: p.select_option('#eqs', 'Headphones'))
    check(page.locator('#bands .band').count() == 5, 'five filters')
    plays = lambda: {5: 'Headphones', 2: 'Night', 3: 'Speakers'}[app.ask()['active'].count('Filter:')]

    def on_home():
        go(app, 'home')
        return plays(), page.input_value('#eqPick'), page.inner_text('#setBy')

    def on_page():
        go(app, 'eq')
        return plays(), page.input_value('#eqs'), page.locator('#bands .band').count()

    check(on_home() == ('Headphones', 'Headphones', ''), f'a profile chosen here is in use, and Home says so: {on_home()}')
    app.do(lambda p: p.select_option('#eqPick', 'Night'))
    check(on_page() == ('Night', 'Night', 2), f'one chosen on Home is open here: {on_page()}')
    app.tell('!running cs2.exe')
    app.wait(900)
    check(on_page() == ('Headphones', 'Headphones', 5), f'and one that a rule sets: {on_page()}')
    check(on_home() == ('Headphones', 'Headphones', 'Set by rule: Counter-Strike 2'), f'Home says which rule: {on_home()}')
    snap(app, shots, 'set-by-rule')
    app.do(lambda p: p.select_option('#eqPick', 'Night'))
    check(on_home() == ('Night', 'Night', ''), 'until another is chosen')
    go(app, 'rules')
    check(page.locator('#rules .rule:first-child .lost').count() == 1, 'and the rule shows what was changed since')
    app.tell('!running')
    app.wait(900)
    go(app, 'eq')
    app.do(lambda p: p.select_option('#eqs', 'Headphones'), 5)
    app.do(lambda p: p.select_option('#eqs', 'Night'), 5)
    app.do(lambda p: p.select_option('#eqs', 'Headphones'), 400)
    check(on_page() == ('Headphones', 'Headphones', 5), 'one after the other: the last')
    app.do(lambda p: p.select_option('#eqs', 'Speakers'))
    app.do(lambda p: p.fill('#bands .band:nth-child(2) [type=range]', '7.5'))
    check('Gain 7.5 dB' in app.ask()['active'], 'a slider is heard at once')
    app.do(lambda p: p.click('#auto'), 400)
    check(float(page.input_value('#preampValue').replace('−', '-')) < -2 and page.is_disabled('#preampValue'), 'automatic preamp')
    app.do(lambda p: p.click('#bands .band:nth-child(2) [data-s]'), 400)
    check('Gain -5 dB' not in app.ask()['active'] and 'Gain 7.5 dB' in app.ask()['active'], 'solo')
    snap(app, shots, 'solo')
    go(app, 'home')
    check('Gain -5 dB' in app.ask()['active'], 'ends with the page')
    go(app, 'eq')
    app.do(lambda p: p.click('#bands .band:nth-child(1) [data-m]'), 400)
    check('Gain -5 dB' not in app.ask()['active'], 'mute')
    app.do(lambda p: p.click('#bands .band:nth-child(3) .type'))
    snap(app, shots, 'types')
    page.keyboard.press('End')
    check(page.evaluate('document.activeElement.textContent') == 'All-pass', 'End goes to the last one')
    page.keyboard.press('n')
    check(page.evaluate('document.activeElement.textContent') == 'Notch', 'and a letter to what starts with it')
    app.do(lambda p: p.click('#menu [data-key=LP]'), 400)
    check('LPQ Fc 9000 Hz' in app.ask()['active'], 'another type')
    app.do(lambda p: p.click('.add'))
    check(page.locator('#bands .band').count() == 4, 'another filter')
    app.do(lambda p: (p.fill('#bands .band:nth-child(4) [data-field=fc]', '1.2k'), p.keyboard.press('Enter')))
    check(page.input_value('#bands .band:nth-child(4) [data-field=fc]') == '1200', 'reads 1.2k')

    app.do(lambda p: p.click('[data-channel=L]'))
    check(page.locator('#bands .band').count() == 6 and page.is_visible('#side'), 'left starts with six flat filters and has its own preamp')
    app.do(lambda p: (p.fill('#sideValue', '-3'), p.keyboard.press('Enter')))
    app.do(lambda p: p.fill('#bands .band:nth-child(1) [type=range]', '-4'), 400)
    check('Channel: L' in app.ask()['active'] and 'Preamp: -3 dB' in app.ask()['active'], 'left on its own')
    app.do(lambda p: p.click('#addTab'))
    app.do(lambda p: (p.fill('#dialog input', 'Bass'), p.keyboard.press('Enter')))
    check(page.inner_text('#tabList .current') == 'Bass' and page.input_value('#sideValue') == '−3.0', "a tab shares its channel's preamp")
    app.do(lambda p: p.fill('#bands .band:nth-child(1) [type=range]', '5'), 400)
    app.do(lambda p: p.click('#tabList .current [data-tab]', button='right'))
    snap(app, shots, 'tabs')
    app.do(lambda p: p.click('#menu button:has-text("Disable")'), 400)
    check('Gain 5 dB' not in app.ask()['active'], 'a tab can be switched off')
    app.do(lambda p: p.click('#tabList .ic'))
    app.do(lambda p: p.click('#menu button:has-text("Delete")'))
    app.do(lambda p: p.click('#dialog .main'))
    check(page.inner_text('#tabList .current') == 'Main', 'and removed')
    app.do(lambda p: p.click('#swap'), 400)
    check('Copy: L=R R=L' in app.ask()['active'], 'swapped')
    app.do(lambda p: p.click('[data-page=home]'), 400)
    page.mouse.move(700, 500)
    app.wait(300)
    snap(app, shots, 'sides')

    go(app, 'eq')
    app.do(lambda p: p.click('#newEq'))
    check(page.input_value('#dialog input') == 'New profile', 'a name for a new EQ')
    app.do(lambda p: p.fill('#dialog input', 'night'))
    check(page.is_disabled('#dialog .main') and 'Name already used' in page.inner_text('#dialog'), 'one that is free')
    snap(app, shots, 'name')
    app.do(lambda p: p.fill('#dialog input', 'New profile'))
    app.do(lambda p: p.keyboard.press('Enter'), 400)
    check(page.input_value('#eqs') == 'New profile' and page.locator('#bands .band').count() == 6, 'a new EQ')
    with tempfile.TemporaryDirectory() as folder:
        both = pathlib.Path(folder, 'HD 600.txt')
        both.write_text('Preamp: -6 dB\nChannel: L\nFilter: ON PK Fc 100 Hz Gain 6 dB Q 1\nChannel: R\nGraphicEQ: 20 1; 1000 0; 20000 3\n')
        mix = pathlib.Path(folder, 'mix.txt')
        mix.write_text('Copy: L=0.5*L+0.5*R R=0.5*L+0.5*R\n')
        app.tell(f'!files {both}|{mix}')
        app.do(lambda p: p.click('#import'), 800)
        check(page.input_value('#eqs') == 'HD 600', 'an untouched EQ takes the name of the file')
        check(page.get_attribute('[data-channel=L]', 'aria-pressed') == 'true' and page.inner_text('#tabList .current') == 'HD 600', 'and shows where the file went')
        check(page.text_content('#parts') == ':HD 600 [R]' and page.input_value('#preampValue') == '−6.0', 'and what else is in it')
        check('mix cannot be combined' in page.inner_text('#note'), f"what became of the other file: {page.inner_text('#note')}")
        snap(app, shots, 'import')
        app.do(lambda p: p.select_option('#eqs', 'mix'))
        check('uses Copy' in page.inner_text('#locked') and page.is_hidden('#bands') and page.is_visible('#swap'), 'an EQ that can only be played')
        export = pathlib.Path(folder, 'out.txt')
        app.tell(f'!files {export}')
        app.do(lambda p: (p.select_option('#eqs', 'HD 600'), p.click('#eqMenu')))
        app.do(lambda p: p.click('#menu button:has-text("Export")'))
        check('GraphicEQ: 20 1; 1000 0; 20000 3' in export.read_text(), 'exported')
    app.do(lambda p: p.click('#eqMenu'))
    app.do(lambda p: p.click('#menu button:has-text("Rename")'))
    app.do(lambda p: (p.fill('#dialog input', 'HD 650'), p.keyboard.press('Enter')), 400)
    check(page.input_value('#eqs') == 'HD 650', 'renamed')
    app.do(lambda p: p.click('#eqMenu'))
    app.do(lambda p: p.click('#menu button:has-text("Delete")'))
    app.do(lambda p: p.click('#dialog .main'), 400)
    check(app.ask()['names'] == ['Headphones', 'mix', 'Night', 'Speakers'], 'deleted')
    app.do(lambda p: p.select_option('#eqs', 'Headphones'))
    app.do(lambda p: p.click('#eqMenu'))
    app.do(lambda p: p.click('#menu button:has-text("Delete")'))
    check('The rules Counter-Strike 2, Headphones use it' in page.inner_text('#dialog'), 'what a profile is used for')
    snap(app, shots, 'delete')
    app.do(lambda p: p.click('#dialog .main'), 400)
    check(page.input_value('#eqs') == 'No EQ' and 'No EAPO profile selected' in page.inner_text('#noEq') and page.is_hidden('#editor'), 'deleted while it was in use: none is')
    snap(app, shots, 'none-selected')
    go(app, 'rules')
    app.do(lambda p: p.click('#rules .rule:nth-child(2) .sw'))
    check(page.is_visible('#ruleDialog') and page.inner_text('#ruleDialog .problem') == 'Choose an EAPO profile', 'its rules ask for another one')
    snap(app, shots, 'missing')
    app.do(lambda p: p.click('#ruleDialog [data-cancel]'))
    check(not page.is_checked('#rules .rule:nth-child(2) .sw'), 'and stay off until then')
    go(app, 'eq')
    app.do(lambda p: p.select_option('#eqs', 'Night'))
    app.do(lambda p: p.hover('#import'), 800)
    check('Impulse responses' in page.inner_text('#tip'), 'tooltip')
    app.do(lambda p: p.select_option('#eqs', 'Speakers'))
    app.do(lambda p: p.hover('#swap'), 800)
    check('Swaps the left and right channels' in page.inner_text('#tip'), 'what the swap does')


def impulse_response(app, shots):
    page = app.page
    go(app, 'eq')
    with tempfile.TemporaryDirectory() as folder:
        room = pathlib.Path(folder, 'Room correction.wav')
        with wave.open(str(room), 'wb') as file:
            file.setparams((1, 2, 44100, 0, 'NONE', None))
            file.writeframes(b'\x00\x40' + b'\x00\x00' * 99)
        app.tell(f'!files {room}')
        app.do(lambda p: p.click('#import'), 600)
    said = page.inner_text('#dialog')
    check('Room correction.wav is invalid' in said and 'File is 44.1kHz' in said and '48kHz' in said and 'Nothing was imported.' in said, f'one at another rate than the DAC is refused: {said}')
    snap(app, shots, 'refused')
    app.do(lambda p: p.click('#dialog .main'))
    check(page.is_hidden('#dialog') and page.inner_text('#parts') == '' and page.input_value('#eqs') == 'Speakers', 'and nothing changed')
    with tempfile.TemporaryDirectory() as folder:
        with wave.open(str(pathlib.Path(folder, 'Room.wav')), 'wb') as file:
            file.setparams((1, 2, 48000, 0, 'NONE', None))
            file.writeframes(b'\x00\x40' + b'\x00\x00' * 99)
        app.tell(f"!files {pathlib.Path(folder, 'Room.wav')}")
        app.do(lambda p: p.click('#import'), 600)
    for _ in range(20):  # a slow PC needs longer than that
        if page.text_content('#parts'):
            break
        app.wait(200)
    parts, asked = page.text_content('#parts'), page.is_visible('#dialog')
    check(parts == ':Room.wav' and not asked, f"the right one is added, and named below: {parts!r} {page.inner_text('#dialog') if asked else ''} {page.inner_text('#note')}")
    snap(app, shots, 'convolution')


def local_peq(app, shots):
    """The DAC's own PEQ in place of Equalizer APO."""
    page = app.page
    go(app, 'dac')
    dim = lambda key: page.eval_on_selector(f'#p-dac [data-key={key}]', 'e => e.closest(".opt").classList.contains("dim")')
    check(dim('peq') and dim('peqRoute') and page.inner_text('#eqWith') == 'Equalizer APO', "the DAC's PEQ isn't used at first")
    go(app, 'set')
    app.do(lambda p: p.click('[data-key=localPeq] [data-v="1"]'))
    check('Equalizer APO will be disabled' in page.inner_text('#dialog'), 'it says that Equalizer APO will be disabled')
    app.do(lambda p: p.click('#dialog .main'), 900)
    check(app.ask()['peq'] == 1 and page.get_attribute('#eqPage', 'data-page') == 'peq', 'EQ1 is on, and its page takes the place of the EAPO profiles')
    check(page.is_disabled('[data-act="apo.selector"]') and page.is_disabled('[data-key=repair]'), 'so is what belongs to Equalizer APO')
    check(page.inner_text('#eqWith') == 'Local PEQ' and page.text_content('#apo .v') == 'On', 'it says so beside the pages')
    snap(app, shots, 'local-set')
    go(app, 'home')
    check(page.locator('#eqPick option').all_inner_texts() == ['EQ1', 'EQ2', 'EQ3'] and page.is_enabled('#eqPick'), 'the profiles of the DAC on Home')
    app.do(lambda p: p.click('#eqOn'), 700)
    check(app.ask()['peq'] == 0, 'EQ turns it off')
    app.do(lambda p: p.click('#eqOn'), 700)
    snap(app, shots, 'local-home')
    go(app, 'dac')
    check(not dim('peq') and not dim('peqRoute'), 'and it can be set')
    app.do(lambda p: p.click('#p-dac [data-key=peq] [data-v="2"]'))
    app.do(lambda p: p.click('#p-dac [data-key=peqRoute] [data-v="2"]'), 700)
    app.do(lambda p: p.click('#p-dac [data-key=peqRoute] [data-v="1"]'), 700)
    known = app.ask()
    check((known['peq'], known['route']) == (2, 1), f'EQ2, only on optical: {known}')
    go(app, 'rules')
    check(page.locator('#rules .lost').count() == 3 and 'Active' not in page.inner_text('#rules'), 'rules for the EAPO profile do nothing')
    snap(app, shots, 'local-rules')
    go(app, 'hotkeys')
    app.do(lambda p: p.click('#newHotkey'))
    app.do(lambda p: p.keyboard.press('Control+Alt+p'))
    app.do(lambda p: p.click('#hotkeyDialog [data-add]'))
    check(page.is_disabled('#menu [data-key=eq]') and page.is_enabled('#menu [data-key=peq]'), 'hotkeys can change it, and not the profile')
    app.do(lambda p: p.click('#menu [data-key=peq]'))
    app.do(lambda p: p.click('#hotkeyDialog [data-cancel]'))
    go(app, 'set')
    app.do(lambda p: p.click('[data-key=localPeq] [data-v="0"]'))
    snap(app, shots, 'to-eapo')
    check('Local PEQ will be disabled' in page.inner_text('#dialog') and app.ask()['peq'] > 0, 'and that Local PEQ will be')
    app.do(lambda p: p.click('#dialog [data-cancel]'))
    check(app.ask()['peq'] > 0, 'cancelled, it stays on')
    app.do(lambda p: p.click('[data-key=localPeq] [data-v="0"]'))
    app.do(lambda p: p.click('#dialog .main'), 900)
    check(app.ask()['peq'] == 0 and page.get_attribute('#eqPage', 'data-page') == 'eq', 'back to Equalizer APO')
    check(app.ask()['mistakes'] == '', 'nothing wrong was sent to the DAC')


def peq_profiles(app, shots):
    """Editing the EQs that are stored in the DAC."""
    page = app.page
    go(app, 'set')
    app.do(lambda p: p.click('[data-key=localPeq] [data-v="1"]'))
    app.do(lambda p: p.click('#dialog .main'), 900)
    go(app, 'peq')
    check(page.is_hidden('#noPeq') and page.locator('#peqFilters .filter').count() == 0, 'an empty one')
    app.do(lambda p: p.click('#peqFilters .add'))
    app.do(lambda p: p.fill('#peqFilters [data-field=g]', '-4.5'))
    app.do(lambda p: p.keyboard.press('Enter'), 500)
    check(app.ask()['peqs'][0].startswith('EQ1|0:PK 1000 -4.5 1.41 True|0:PK 1000 -4.5'), f"a filter is in the DAC: {app.ask()['peqs'][0]}")
    app.do(lambda p: p.click('#p-peq [data-side=R]'))
    app.do(lambda p: p.fill('#peqPreamp', '-3'))
    app.do(lambda p: p.keyboard.press('Enter'), 500)
    check(app.ask()['peqs'][0] == 'EQ1|0:PK 1000 -4.5 1.41 True|-3:PK 1000 -4.5 1.41 True', 'a preamp for one side')
    app.do(lambda p: p.click('#peqMenu'))
    app.do(lambda p: p.click('#menu button:has-text("Rename")'))
    app.do(lambda p: p.fill('#dialog input', 'Bright room set'))
    check(len(page.input_value('#dialog input')) == 14, 'a name as long as the DAC has room for')
    app.do(lambda p: p.fill('#dialog input', 'Room'))
    app.do(lambda p: p.click('#dialog .main'), 2500)
    check(page.inner_text('#peqs option:checked') == 'EQ1: Room' and app.ask()['peqs'][0].startswith('Room|'), 'its name')
    check(page.get_attribute('#p-peq [data-side=R]', 'aria-pressed') == 'true', 'the page stays where it was after the DAC was asked')
    snap(app, shots, 'peq-profile')
    app.tell('!files ' + shot_file(shots, 'In.txt', 'Preamp: -2 dB\r\nFilter: ON LSC Fc 100 Hz Gain 3 dB Q 0.7\r\n'))
    app.do(lambda p: p.click('#peqImport'), 600)
    check(app.ask()['peqs'][0] == 'Room|-2:LS 100 3 0.7 True|-2:LS 100 3 0.7 True' and page.locator('#peqFilters .filter').count() == 1, 'from a file')
    app.tell('!files ' + shot_file(shots, 'Bad.txt', 'Preamp: -30 dB\r\nFilter: ON PK Fc 100 Hz Gain 3 dB Q 0.7\r\n'))
    app.do(lambda p: p.click('#peqImport'), 600)
    check(page.inner_text('#note').startswith('Could not import Bad.txt. Its preamp'), page.inner_text('#note'))
    app.tell('!files ')
    app.do(lambda p: p.select_option('#peqs', '1'), 900)
    check(app.ask()['peq'] == 2 and page.locator('#peqFilters .filter').count() == 0, 'another one')
    app.tell('!peq 1')
    app.do(lambda p: None, 900)
    check(page.locator('#peqFilters .filter').count() == 1, 'changed elsewhere, the page shows it')
    app.tell('!keeps on')
    app.do(lambda p: p.click('#peqFilters .filter [data-m]'), 3000)
    check(page.inner_text('#note') == 'Could not save the change to the DAC' and page.get_attribute('#peqFilters .filter [data-m]', 'aria-pressed') == 'false', 'what the DAC refuses is said, and undone')
    app.tell('!keeps off')
    app.do(lambda p: p.click('#peqMenu'))
    app.do(lambda p: p.click('#menu button:has-text("Reset")'))
    app.do(lambda p: p.click('#dialog .main'), 900)
    check(app.ask()['peqs'][1] == 'EQ2|0:|0:' and page.locator('#peqFilters .filter').count() == 0, 'reset')
    check(app.ask()['mistakes'] == '', 'nothing wrong was sent to the DAC')


def shot_file(shots, name, text):
    import os, tempfile
    path = os.path.join(tempfile.mkdtemp(), name)
    with open(path, 'w', newline='') as f:
        f.write(text)
    return path


def snapshots(app, shots):
    page = app.page
    go(app, 'home')

    def save(name):
        app.do(lambda p: p.click('#snapshot'))
        app.do(lambda p: p.click('#menu button:has-text("Save as new snapshot")'))
        app.do(lambda p: p.fill('#dialog input', name))
        app.do(lambda p: p.click('#dialog .main'), 300)

    on = lambda: page.inner_text('#snapshot span') if 'on' in (page.get_attribute('#snapshot', 'class') or '').split() else None
    check(page.is_enabled('#snapshot') and on() is None, 'none at first')
    save('Phones')
    check(on() == 'Phones', 'saved, its name is on the button')
    app.do(lambda p: p.select_option('#eqPick', 'Night'), 300)
    check(on() is None, 'until something is changed')
    save('Late')
    app.do(lambda p: p.click('#snapshot'))
    snap(app, shots, 'snapshots')
    app.do(lambda p: p.click('#menu button:has-text("Phones")'), 1500)
    check(on() == 'Phones' and page.input_value('#eqPick') != 'Night', 'recalled')
    app.do(lambda p: p.click('#snapshot'))
    app.do(lambda p: p.click('#menu button[aria-label="More for Late"]'))
    app.do(lambda p: p.click('#menu button:has-text("Rename")'))
    app.do(lambda p: p.fill('#dialog input', 'phones'))
    check(page.is_disabled('#dialog .main'), 'no two with the same name')
    app.do(lambda p: p.fill('#dialog input', 'Evening'))
    app.do(lambda p: p.click('#dialog .main'), 300)
    check(app.ask()['snapshots'] == ['Phones', 'Evening'], 'renamed')

    go(app, 'hotkeys')
    app.do(lambda p: p.click('#newHotkey'))
    app.do(lambda p: p.keyboard.press('Control+Alt+s'))
    app.do(lambda p: p.click('#hotkeyDialog [data-add]'))
    app.do(lambda p: p.click('#menu [data-key=snapshot]'))
    check(page.locator('#hotkeyDialog [data-list=do] select').count() == 1, 'only which one')
    app.do(lambda p: p.select_option('#hotkeyDialog [data-list=do] select', label='Evening'))
    app.do(lambda p: p.click('#hotkeyDialog [data-add]'))
    check(page.is_disabled('#menu [data-key=mute]') and page.is_enabled('#menu [data-key=notify]'), 'nothing goes with it but a notification')
    snap(app, shots, 'snapshot-hotkey')
    app.do(lambda p: p.keyboard.press('Escape'))
    app.do(lambda p: p.click('#hotkeyDialog .main'), 300)
    check('Recall snapshot' in page.inner_text('#hotkeys') and 'Evening' in page.inner_text('#hotkeys'), 'in the list')
    app.tell('!press 3 83')
    app.do(lambda p: None, 1500)
    go(app, 'home')
    check(on() == 'Evening' and page.input_value('#eqPick') == 'Night', 'the hotkey recalls it')

    go(app, 'set')
    app.do(lambda p: p.click('[data-act=tray]'))
    app.do(lambda p: p.click('#newItem'))
    app.do(lambda p: p.click('#trayDialog [data-add]'))
    app.do(lambda p: p.click('#menu [data-key=snapshot]'))
    check(page.input_value('#trayDialog .named input') == 'Recall snapshot', 'an item of the tray menu to choose one')
    app.do(lambda p: p.click('#trayDialog .main'), 300)

    go(app, 'eq')
    app.do(lambda p: p.select_option('#p-eq select', 'Night'), 400)
    app.do(lambda p: p.click('#p-eq [aria-label=More]'))
    app.do(lambda p: p.click('#menu button:has-text("Delete")'))
    check('The snapshot Evening uses it and will be set to None.' in page.inner_text('#dialog'), page.inner_text('#dialog'))
    app.do(lambda p: p.click('#dialog [data-cancel]'))

    go(app, 'home')
    app.do(lambda p: p.click('#snapshot'))
    app.do(lambda p: p.click('#menu button[aria-label="More for Evening"]'))
    app.do(lambda p: p.click('#menu button:has-text("Delete")'))
    check('Hotkeys and menu items that recall it will also be deleted.' in page.inner_text('#dialog'), 'it says what goes with it')
    app.do(lambda p: p.click('#dialog .main'), 400)
    check(app.ask()['snapshots'] == ['Phones'] and on() is None, 'deleted')
    go(app, 'hotkeys')
    check('No hotkeys' in page.inner_text('#hotkeys'), 'and the hotkey')
    check(app.ask()['mistakes'] == '', 'nothing wrong was sent to the DAC')


def together(app, shots):
    """Settings that only make sense together, and rules that undo each other."""
    page = app.page
    go(app, 'rules')
    parts = lambda dialog: page.locator(f'#{dialog} [data-list=do] .part > span').all_inner_texts()

    def add(dialog, key, side='do'):
        app.do(lambda p: p.click(f'#{dialog} [data-list={side}] [data-add]'))
        if not page.is_visible(f'#menu [data-key={key}]'):
            app.do(lambda p: p.click('#menu summary'))
        app.do(lambda p: p.click(f'#menu [data-key={key}]'))

    app.do(lambda p: p.click('#newRule'))
    add('ruleDialog', 'lock', 'when')
    add('ruleDialog', 'outs')
    app.do(lambda p: p.select_option('#ruleDialog [data-list=do] select', label='Headphones'))
    check(parts('ruleDialog') == ['Output', 'Line out / optical fixed 0dB'], f"headphones: fixed 0 dB is off with them {parts('ruleDialog')}")
    check(page.locator('#ruleDialog [data-list=do] .part:nth-of-type(2) .ic').count() == 0, 'and that cannot be taken away')
    snap(app, shots, 'together-phones')
    app.do(lambda p: p.select_option('#ruleDialog [data-list=do] select', label='Line out'))
    check(parts('ruleDialog') == ['Output'], 'line out needs nothing')
    app.do(lambda p: p.click('#ruleDialog [data-list=do] .part .ic'))
    add('ruleDialog', 'fixed')
    check('Add line out / optical fixed 0dB?' in page.inner_text('#dialog'), 'adding it is asked about')
    app.do(lambda p: p.click('#dialog [data-cancel]'))
    check(parts('ruleDialog') == [], 'cancelled')
    add('ruleDialog', 'fixed')
    app.do(lambda p: p.click('#dialog .main'))
    check(parts('ruleDialog') == ['Line out / optical fixed 0dB', 'Output'], 'with its output')
    check(page.locator('#ruleDialog [data-list=do] option:disabled').count() == 4, 'which cannot be headphones')
    snap(app, shots, 'together-fixed')
    app.do(lambda p: p.click('#ruleDialog .part:has-text("fixed") .ic'))
    check(parts('ruleDialog') == [], 'and goes with it')
    add('ruleDialog', 'vol')
    add('ruleDialog', 'optVol')
    check(parts('ruleDialog')[-1] == 'Link LO/HP and OPT volumes', 'two volumes are not linked')
    app.do(lambda p: p.click('#ruleDialog [data-cancel]'))

    def rule(name, when, does):
        app.do(lambda p: p.click('#newRule'))
        app.do(lambda p: p.fill('.title input', name))
        add('ruleDialog', when[0], 'when')
        app.do(lambda p: p.select_option('#ruleDialog [data-list=when] [data-part=v]', label=when[1]))
        add('ruleDialog', does[0])
        app.do(lambda p: p.select_option('#ruleDialog [data-list=do] [data-part=v]', label=does[1]))
        app.do(lambda p: p.click('#ruleDialog .main'), 400)

    rule('Bright', ('bright', '1'), ('filter', 'F-2 Linear phase fast (apodizing)'))
    check(not page.is_visible('#ruleDialog'), 'a rule')
    rule('Dark', ('filter', 'F-2 Linear phase fast (apodizing)'), ('bright', '3'))
    said = page.inner_text('#ruleDialog .problem')
    check(said == 'Rule conflict with Bright: they would keep undoing each other', f'another that undoes it cannot be saved: {said}')
    snap(app, shots, 'loop')
    app.do(lambda p: p.click('#ruleDialog [data-cancel]'))
    check(app.ask()['mistakes'] == '', 'nothing wrong was sent to the DAC')


def rules(app, shots):
    page = app.page
    go(app, 'rules')
    check(page.inner_text('#rules .rule:nth-child(3) .live') == 'Active', 'the rule for speakers is active')
    app.do(lambda p: p.click('#newRule'))
    check(page.input_value('.title input') == 'Rule 1' and page.is_disabled('#ruleDialog .main'), 'a new rule has a name')
    app.do(lambda p: p.keyboard.type('Speakers'))
    check(page.inner_text('#ruleDialog .problem') == 'Name already used', 'no other rule has it')
    app.do(lambda p: p.fill('.title input', 'Late'))
    app.do(lambda p: p.click('[data-list=when] [data-add]'))
    snap(app, shots, 'conditions')
    check(page.is_visible('#menu [data-key=time]') and page.is_hidden('#menu [data-key=filter]'), 'the usual conditions, and the others under Advanced')
    app.do(lambda p: p.click('#menu summary'))
    snap(app, shots, 'conditions2')
    app.do(lambda p: p.click('#menu [data-key=optVol]'))
    app.do(lambda p: p.click('[data-list=when] [data-add]'))
    app.do(lambda p: p.click('#menu summary'))
    app.do(lambda p: p.click('#menu [data-key=mute]'))
    app.do(lambda p: p.click('[data-list=when] [data-add]'))
    app.do(lambda p: p.click('#menu summary'))
    app.do(lambda p: p.click('#menu [data-key=filter]'))
    waits = lambda n, control: page.locator('[data-list=when] .part').nth(n).locator(control)
    app.do(lambda p: waits(2, '[data-part=v]').select_option('5'))
    app.do(lambda p: waits(1, '[data-part=op]').select_option('1'))
    app.do(lambda p: (p.fill('[data-list=when] input[data-step]', '-41'), p.keyboard.press('Tab')))
    app.do(lambda p: p.click('[data-list=do] [data-add]'))
    app.do(lambda p: p.click('#menu [data-key=mute]'))
    check(page.inner_text('#ruleDialog .problem') == 'Rule conflict: this action would end its own rule', 'an action that ends its own rule')
    snap(app, shots, 'waits')
    app.do(lambda p: p.click('[data-list=do] .part .ic'))
    for _ in range(3):
        app.do(lambda p: waits(0, '.ic').click())
    app.do(lambda p: p.click('[data-list=when] [data-add]'))
    app.do(lambda p: p.click('#menu [data-key=out]'))
    app.do(lambda p: p.click('[data-list=do] [data-add]'))
    app.do(lambda p: p.click('#menu [data-key=vol]'))
    app.do(lambda p: p.click('[data-list=do] [data-add]'))
    check(page.is_disabled('#menu [data-key=vol]') and page.is_enabled('#menu [data-key=mute]'), 'what is used already is greyed out')
    snap(app, shots, 'actions')
    check(page.is_visible('#menu [data-key=bright]') and page.is_hidden('#menu [data-key=standby]'), 'what rarely goes with a rule is under Advanced')
    app.do(lambda p: p.click('#menu summary'))
    snap(app, shots, 'actions2')
    app.do(lambda p: p.click('#menu [data-key=k1]'))
    check(page.locator('[data-list=do] option:disabled').all_text_contents() == ['Local PEQ profile', 'Local PEQ output routing'], 'the knob has no use for the PEQ that is off')
    app.do(lambda p: p.click('[data-list=do] .part:nth-of-type(2) .ic'))
    app.do(lambda p: p.click('[data-list=when] [data-add]'))
    app.do(lambda p: p.click('#menu [data-key=time]'))
    app.do(lambda p: (p.fill('[data-part=to]', '22:00'), p.keyboard.press('Tab')))
    check(page.inner_text('#ruleDialog .problem') == 'Choose two different times', 'a time that never comes')
    snap(app, shots, 'rule')
    app.do(lambda p: waits(1, '.ic').click())
    app.do(lambda p: waits(0, '[data-part=op]').select_option(label='includes'))
    app.do(lambda p: (p.fill('[data-list=do] input', '-40'), p.keyboard.press('Tab')))
    app.do(lambda p: p.click('#ruleDialog .main'), 900)
    check(page.locator('#rules .rule').count() == 5 and app.ask()['volume'] == -40, 'the rule works at once')
    check("output includes Line out" in page.inner_text('#rules .rule:nth-child(5)'), 'in words')
    app.do(lambda p: p.click('#rules .rule:nth-child(5) .sw'), 1500)
    check(app.ask()['volume'] == -34, 'and ends when the rule is switched off')

    app.do(lambda p: p.click('#rules .rule:nth-child(1) .open'))
    app.do(lambda p: p.select_option('[data-list=when] [data-part=state]', '1'))
    check(page.input_value('[data-list=when] [data-part=state]') == '1', 'is not open')
    app.tell('!files C:/Games/Doom.exe')
    app.do(lambda p: p.click('[data-browse]'))
    app.do(lambda p: p.click('[data-list=when] [data-add]'))
    app.do(lambda p: p.click('#menu [data-key=day]'))
    snap(app, shots, 'program')
    app.do(lambda p: p.click('.days [data-v="5"]'))
    app.do(lambda p: p.click('#ruleDialog [data-restore]'))
    app.do(lambda p: p.click('#ruleDialog [data-cancel]'))
    check(app.ask()['rules'][0]['when'][0]['v'] == 'cs2.exe', 'cancelled: nothing changed')
    app.tell('!running cs2.exe')
    app.wait(1500)
    check(page.locator('#rules .lost').count() == 1 and app.ask()['live'] == 2, 'a game starts')
    app.tell('!running ')
    app.wait(1500)

    app.do(lambda p: p.click('#rules .rule:nth-child(2) .open', button='right'))
    snap(app, shots, 'rulemenu')
    app.do(lambda p: p.click('#menu button:has-text("Duplicate")'))
    app.do(lambda p: p.click('#dialog .main'))
    names = lambda: [rule['name'] for rule in app.ask()['rules']]
    check(names() == ['Counter-Strike 2', 'Headphones', 'Headphones (2)', 'Speakers', 'Quiet at night', 'Late'], 'duplicated')
    from_ = page.locator('#rules .rule:nth-child(3) .grip').bounding_box()
    to = page.locator('#rules .rule:nth-child(1)').bounding_box()
    page.mouse.move(from_['x'] + 10, from_['y'] + 10)
    page.mouse.down()
    page.mouse.move(from_['x'] + 10, to['y'] + 60, steps=5)
    page.mouse.move(from_['x'] + 10, to['y'] + 5, steps=5)
    page.mouse.up()
    app.wait()
    check(names()[0] == 'Headphones (2)', f'dragged to the top: {names()}')
    app.do(lambda p: p.focus('#rules .rule:nth-child(1) .grip'))
    app.do(lambda p: p.keyboard.press('ArrowDown'))
    check(names()[1] == 'Headphones (2)', 'moved with the keyboard')
    app.do(lambda p: p.click('#rules .rule:nth-child(2) .open', button='right'))
    app.do(lambda p: p.click('#menu button:has-text("Delete")'))
    app.do(lambda p: p.click('#dialog .main'))
    check('Headphones (2)' not in names(), 'deleted')
    go(app, 'home')
    check(page.input_value('#eqPick') == 'Speakers', 'the EQ is still the one of the rule')


def hotkeys(app, shots):
    page = app.page
    dialog = '#hotkeyDialog '
    part = lambda n: f'{dialog}[data-list=do] .part:nth-of-type({n}) '
    add = lambda key: (app.do(lambda p: p.click(dialog + '[data-add]')), app.do(lambda p: p.click(f'#menu [data-key={key}]')))
    how = lambda n, label: app.do(lambda p: p.select_option(part(n) + '[data-part=how]', label=label))
    said = lambda: page.locator('.hotkey .say span').evaluate_all('all => all.map((e) => [...e.childNodes].map((n) => n.textContent).join(" "))')
    problem = lambda: page.inner_text(dialog + '.title .problem')

    go(app, 'hotkeys')
    check('No hotkeys' in page.inner_text('#hotkeys'), 'an empty page says so')
    snap(app, shots, 'nohotkeys')
    app.do(lambda p: p.click('#hotkeys [data-new]'))
    check(page.inner_text('#keys') == 'Press the keys' and page.is_disabled(dialog + '.main'), 'a new hotkey waits for its keys')
    snap(app, shots, 'waiting')
    page.keyboard.down('Control')
    check(page.inner_text('#keys').replace('\n', '') == 'Ctrl…', 'modifiers show at once')
    snap(app, shots, 'held')
    page.keyboard.up('Control')
    app.do(lambda p: p.keyboard.press('m'))
    check(problem() == 'Add Ctrl, Alt or Win', 'a letter alone is for typing')
    snap(app, shots, 'letter')
    app.do(lambda p: p.click('#keys'))
    app.do(lambda p: p.keyboard.press('Control+Alt+m'))
    check(page.locator('#keys kbd').all_inner_texts() == ['Ctrl', 'Alt', 'M'] and problem() == 'Add an action', 'with others it can be used')
    app.do(lambda p: p.click('#keys'))
    app.do(lambda p: p.keyboard.press('Escape'))
    check(page.is_visible('#hotkeyDialog') and page.locator('#keys kbd').count() == 3, 'Escape keeps the keys')

    app.do(lambda p: p.click(dialog + '[data-add]'))
    snap(app, shots, 'hotkeymenu')
    check(page.is_hidden('#menu [data-key=standby]') and page.is_visible('#menu [data-key=filter]'), 'what is set once is under Advanced')
    app.do(lambda p: p.click('#menu summary'))
    check(page.is_visible('#menu [data-key=standby]'), 'which opens')
    snap(app, shots, 'advanced')
    app.do(lambda p: p.click('#menu summary'))
    check(page.is_hidden('#menu [data-key=standby]'), 'and closes')
    app.do(lambda p: p.click('#menu [data-key=mute]'))
    add('vol')
    app.do(lambda p: (p.fill(part(2) + 'input', '2.4'), p.keyboard.press('Tab')))
    check(page.input_value(part(2) + 'input') == '2.5', 'steps are half decibels')
    how(2, 'Decrease by minimum step')
    check(page.locator(part(2) + 'input').count() == 0, 'the minimum step has no number')
    snap(app, shots, 'minimum')
    app.do(lambda p: p.click(dialog + '.main'))
    check(said()[1] == 'Line out / headphones volume Decrease by minimum step', f'and says so in the list: {said()[1]}')
    app.do(lambda p: p.click('#hotkeys .open'))
    check(page.eval_on_selector(part(2) + '[data-part=how]', 'e => e.selectedOptions[0].text') == 'Decrease by minimum step', 'and when it is opened again')
    how(2, 'Increase by')
    check(page.input_value(part(2) + 'input') == '1', 'a number again')
    app.do(lambda p: (p.fill(part(2) + 'input', '2.5'), p.keyboard.press('Tab')))
    add('eq')
    how(3, 'Next')
    app.do(lambda p: p.click('.among'))
    app.do(lambda p: p.click('#menu button:has-text("Night")'))
    check(page.is_visible('#menu') and page.inner_text('.among') == '2 of 4', 'only some EQs')
    snap(app, shots, 'among')
    app.do(lambda p: p.click('#menu button:has-text("Speakers")'))
    check(page.inner_text('.among') == '2 of 4', 'two are left at least')
    app.do(lambda p: p.click(dialog + '.title h2'))
    add('outs')
    app.do(lambda p: p.select_option(part(4) + '[data-part=v]', label='Headphones'))
    add('bright')
    how(6, 'While held')
    app.do(lambda p: p.select_option(part(6) + '[data-part=v]', label='3'))
    add('notify')
    snap(app, shots, 'hotkey')
    app.do(lambda p: p.click(dialog + '.main'))
    wanted = ['DAC mute Toggle', 'Line out / headphones volume Increase by 2.5dB', 'EAPO profile Next', 'Output Headphones', 'Line out / optical fixed 0dB Off', 'Screen brightness 3 while held', 'Notification (forced)']
    check(said() == wanted, f'in words: {said()}')
    app.tell('!press 3 77')
    app.wait(600)
    check(app.ask()['output'] == 2, 'pressing it works')

    app.do(lambda p: p.click('.hotkey .open'))
    check(page.inner_text(part(7)) == 'Notification (forced)', 'its own notification is kept')
    how(1, 'Off while held')
    app.do(lambda p: p.click(part(2) + '.ic'))
    app.do(lambda p: p.click(dialog + '.main'))
    check(said()[:2] == ['DAC mute Off while held', wanted[2]], f'changed: {said()}')
    app.do(lambda p: p.click('#newHotkey'))
    app.do(lambda p: p.keyboard.press('Control+Alt+m'))
    check(problem() == 'Already used by another hotkey', 'keys can only be used once')
    app.do(lambda p: p.click('#keys'))
    app.do(lambda p: p.keyboard.press('F9'))
    add('scene')
    how(1, 'Next')
    app.do(lambda p: p.click('.among'))
    check(page.locator('#menu [aria-checked=true]').count() == 3, 'every scene')
    app.do(lambda p: p.click('#menu button:has-text("cycle through")'))
    check(page.inner_text('.among') == 'Same as "Options to cycle through" in DAC settings' and page.is_disabled('#menu button:has-text("C2")'), 'or the ones the DAC goes through')
    snap(app, shots, 'follow')
    app.do(lambda p: p.click('#menu button:has-text("cycle through")'))
    check(page.inner_text('.among') == 'All' and page.is_enabled('#menu button:has-text("C2")'), 'and back')
    app.do(lambda p: p.click('#menu button:has-text("cycle through")'))
    app.do(lambda p: p.click(dialog + '.title h2'))
    app.do(lambda p: p.click(dialog + '.main'))
    check(said()[-1] == 'Recall local scene Next', f'in words: {said()[-1]}')
    snap(app, shots, 'hotkeys')
    app.do(lambda p: p.click('.hotkey:nth-child(2) .sw'))
    check(page.locator('.hotkey.no').count() == 1, 'switched off')
    app.do(lambda p: p.click('.hotkey:nth-child(2) .open', button='right'))
    app.do(lambda p: p.click('#menu button:has-text("Delete")'))
    app.do(lambda p: p.click('#dialog .main'))
    check(page.locator('.hotkey').count() == 1, 'deleted')


def settings(app, shots):
    page = app.page
    go(app, 'set')
    app.do(lambda p: p.click('#p-set [data-key=repair]'))
    check(not page.is_checked('#p-set [data-key=repair]'), 'a setting')
    rules = '#p-set [data-key="notice.rules"]'
    check(not page.is_checked('#p-set [data-key=notify]') and not page.locator(rules).count(), 'no notifications at first')
    app.do(lambda p: p.click('#p-set [data-key=notify]'))
    check(page.locator('#p-set [data-key^="notice."]:checked').count() == 0, 'and none picked')
    app.do(lambda p: p.click(rules))
    check(page.is_checked(rules), 'only what the user picks')
    check(page.eval_on_selector_all('#p-set .col', 'all => all.every((e) => e.scrollHeight - e.clientHeight <= 0)'), 'everything fits')
    check(page.text_content('#apo .v') == 'On' and page.is_disabled('#apo'), 'Equalizer APO is fine')
    dialog = '#trayDialog '
    entries = lambda: page.locator(dialog + '.pick-item').all_inner_texts()
    part = lambda n: f'{dialog}.part:nth-of-type({n}) '
    add = lambda key: (app.do(lambda p: p.click(dialog + '[data-add]')), app.do(lambda p: p.click(f'#menu [data-key={key}]')))
    how = lambda n, label: app.do(lambda p: p.select_option(part(n) + '[data-part=how]', label=label))
    name = lambda: page.input_value(dialog + '.named input')
    app.do(lambda p: p.click('[data-act=tray]'))
    check(entries() == ['EAPO profile', 'EAPO EQ', 'Recall local scene', 'Output'], f"the tray icon's menu: {entries()}")
    app.do(lambda p: p.click('#newItem'))
    check(page.is_disabled(dialog + '.main'), 'a new item does nothing yet')
    add('input')
    check(name() == 'Input' and page.inner_text(part(1) + '.among') == 'All', 'it opens a list, and is called after what it does')
    how(1, 'Set to')
    check(name() == 'Input USB', 'the name goes along')
    add('outs')
    app.do(lambda p: p.click(part(2) + '.among'))
    app.do(lambda p: p.click('#menu button:has-text("Optical")'))
    app.do(lambda p: p.click(dialog + '.title h2'))
    check(page.inner_text(part(2) + '.among') == '6 of 7', 'only some outputs')
    add('filter')
    check('Choose from a list' not in page.locator(part(3) + '[data-part=how] option').all_inner_texts(), 'only one list in an item')
    app.do(lambda p: p.click(part(3) + '.ic'))
    app.do(lambda p: p.fill(dialog + '.named input', 'Listen'))
    how(1, 'Next')
    check(name() == 'Listen', "the user's own name stays")
    snap(app, shots, 'trayitem')
    check(entries()[-1] == 'Listen', 'added at the end')
    app.do(lambda p: p.focus(dialog + '.item:last-child .grip'))
    app.do(lambda p: p.keyboard.press('ArrowUp'))
    check(entries()[-2:] == ['Listen', 'Output'], 'moved by a key')
    a, b = (page.locator(f'{dialog}.item:nth-child({n}) .grip').bounding_box() for n in (1, 3))
    page.mouse.move(a['x'] + 9, a['y'] + 9)
    page.mouse.down()
    page.mouse.move(b['x'] + 9, b['y'] + 10)
    page.mouse.move(b['x'] + 9, b['y'] + b['height'] - 5)
    page.mouse.up()
    app.wait()
    check(entries()[:3] == ['EAPO EQ', 'Recall local scene', 'EAPO profile'], f'and with the mouse: {entries()}')
    app.do(lambda p: p.click(dialog + '.item:first-child .pick-item'))
    app.do(lambda p: p.click(dialog + '[data-delete]'))
    check(len(entries()) == 4, 'deleted')
    app.do(lambda p: p.click(dialog + '.main'))
    app.do(lambda p: p.click('[data-act=tray]'))
    check(entries() == ['Recall local scene', 'EAPO profile', 'Listen', 'Output'], f'saved: {entries()}')
    app.do(lambda p: p.click(dialog + '[data-delete]'))
    app.do(lambda p: p.click(dialog + '[data-cancel]'))
    app.do(lambda p: p.click('[data-act=tray]'))
    check(len(entries()) == 4, 'cancelled: nothing changed')
    app.do(lambda p: p.click(dialog + '[data-cancel]'))
    snap(app, shots, 'settings')
    app.do(lambda p: p.click('[data-act="dac.reset"]'))
    snap(app, shots, 'reset')
    app.do(lambda p: p.click('#dialog [data-cancel]'))
    check(app.ask()['resets'] == '', 'a reset is asked about')
    app.do(lambda p: p.click('[data-act="dac.reset"]'))
    app.do(lambda p: p.click('#dialog .main'), 500)
    check(app.ask()['resets'] == 'settings ', 'and done without the PEQs if so chosen')
    app.wait(3500)
    backup = pathlib.Path(tempfile.mkdtemp(), 'Backup.zip')
    app.tell(f'!files {backup}')
    app.do(lambda p: p.click('[data-act="backup.save"]'), 500)
    check(backup.exists() and 'Saved as Backup.zip' in page.inner_text('#note'), 'a backup is saved')
    app.do(lambda p: p.click('[data-act="app.reset"]'))
    snap(app, shots, 'app-reset')
    app.do(lambda p: p.click('#dialog button:has-text("Delete everything")'), 700)
    app.do(lambda p: p.click('[data-page="rules"]'))
    check(page.is_visible('#rules .empty') or 'No rules' in page.inner_text('#rules'), 'everything can be deleted: no rules')
    app.do(lambda p: p.click('[data-page="set"]'))
    check(page.text_content('[data-key=localPeq] .on') == 'Local PEQ', 'Local PEQ is what it is at first')
    app.do(lambda p: p.click('[data-key=localPeq] [data-v="0"]'))
    app.do(lambda p: p.click('#dialog .main'), 700)
    app.do(lambda p: p.click('[data-page="eq"]'))
    check('No EAPO profiles' in page.inner_text('#noEq'), 'and no profiles')
    app.do(lambda p: p.click('[data-page="set"]'))
    app.do(lambda p: p.click('[data-act="backup.restore"]'), 500)
    snap(app, shots, 'restore')
    check(page.locator('#dialog button').all_inner_texts() == ['Restore', 'Restore with Local PEQ profiles', 'Cancel'], 'the Local PEQ profiles only if asked for')
    app.do(lambda p: p.click('#dialog .main'), 900)
    app.do(lambda p: p.click('[data-page="eq"]'))
    check(page.is_hidden('#noEq') and page.locator('#eqs option').count() > 0, 'the backup brings them back')
    broken = backup.with_name('Broken.zip')
    broken.write_text('no zip')
    app.tell(f'!files {broken}')
    app.do(lambda p: p.click('[data-page="set"]'))
    app.do(lambda p: p.click('[data-act="backup.restore"]'), 500)
    check('is not a working backup' in page.inner_text('#note') and page.is_hidden('#dialog'), 'and says if a file is none')
    app.errors.clear()   # that message is one


def reasons(app, shots):
    """What is greyed out says why, and what is missing is named."""
    page = app.page
    tip = lambda: page.inner_text('#tip') if page.is_visible('#tip') else ''

    def why(target):
        box = page.locator(target).first.bounding_box()
        page.mouse.move(1290, 300)
        app.wait(100)
        page.mouse.move(box['x'] + box['width'] / 2, box['y'] + box['height'] / 2)
        app.wait(800)
        return tip()

    go(app, 'home')
    check(page.is_hidden('#away'), 'nothing in the way while the DAC is there')
    check(page.is_disabled('#gain') and why('#gain') == '', f'Home has no tooltips: {tip()}')
    snap(app, shots, 'why-home')
    go(app, 'dac')
    check('Available when headphones are selected as an output.' in why('#p-dac .opt:has([data-key=gain]) .info'), f'DAC settings: {tip()}')
    snap(app, shots, 'why-dac')
    go(app, 'rules')
    app.do(lambda p: p.click('#newRule'))
    said = lambda: page.inner_text('#ruleDialog .problem')
    check(said() == 'Add a condition', f'a new rule: {said()}')
    snap(app, shots, 'missing-rule')
    app.do(lambda p: p.click('[data-list=when] [data-add]'))
    app.do(lambda p: p.click('#menu [data-key=out]'))
    check(said() == 'Add an action', f'then: {said()}')
    app.do(lambda p: p.click('[data-list=do] [data-add]'))
    app.do(lambda p: p.click('#menu [data-key=mute]'))
    check(said() == '' and page.is_enabled('#ruleDialog .main'), 'and nothing more')
    app.do(lambda p: p.click('[data-list=do] [data-add]'))
    check(why('#menu [data-key=mute]') == 'Already added', f'inside a window too: {tip()}')
    snap(app, shots, 'why-menu')
    app.do(lambda p: p.keyboard.press('Escape'))
    app.do(lambda p: p.click('[data-list=when] [data-add]'))
    app.do(lambda p: p.click('#menu [data-key=time]'))
    app.do(lambda p: p.click('[data-list=when] [data-add]'))
    app.do(lambda p: p.click('#menu [data-key=day]'))
    snap(app, shots, 'overnight')
    check('starts on' in page.inner_text('[data-list=when]'), 'a night belongs to the day it starts on')
    app.do(lambda p: p.click('#ruleDialog [data-cancel]'))
    app.do(lambda p: p.click('#rules .rule:first-child .more'))
    check(page.locator('#menu button').all_inner_texts() == ['Edit', 'Rename', 'Duplicate', 'Move up', 'Move down', 'Delete'], 'the same menu as a right-click')
    snap(app, shots, 'more-rule')
    app.do(lambda p: p.keyboard.press('Escape'))
    go(app, 'eq')
    app.tell('!plug out')
    app.wait(500)
    check(page.is_hidden('#away'), 'the EAPO profiles work without the DAC')
    check(page.is_enabled('#newEq') and [b.get_attribute('data-page') for b in page.query_selector_all('nav [data-page]:disabled')] == ['dac', 'rules', 'hotkeys'], 'what needs it is greyed out')
    snap(app, shots, 'away-eq')
    check(why('nav [data-page=dac]') == 'DAC not connected', f'and says so: {tip()}')
    go(app, 'home')
    app.wait(1200)
    check(page.inner_text('#away b') == 'DAC not connected' and page.is_hidden('#away button'), 'Home says so')
    for problem, said, short in (('NotSupported', 'DAC not supported', 'Not supported'), ('InUse', 'DAC in use by another program', 'In use'), ('OldFirmware', 'DAC firmware not supported. Update it with TOPPING Home.', 'Not supported'), ('NewFirmware', 'DAC firmware not supported. Update DAC Control.', 'Not supported'), ('NotAnswering', 'DAC not answering. Unplug it and plug it in again.', 'Not answering'), ('NotRecognized', 'DAC not connected', 'Not connected')):
        app.tell(f'!problem {problem}')
        app.wait()
        check((page.inner_text('#away b'), page.inner_text('#dacState')) == (said, short), f'{problem}: {page.inner_text("#away b")}')
        snap(app, shots, f'away-{problem}')
    app.tell('!problem None')
    app.wait()
    snap(app, shots, 'away-home')
    app.tell('!plug in')
    app.wait(1000)
    go(app, 'rules')
    app.tell('!plug out')
    app.wait(1700)
    check(page.is_visible('#away') and page.get_attribute('#p-rules', 'inert') is not None, 'also a page that is open')
    snap(app, shots, 'away-rules')
    app.tell('!plug in')
    app.wait(1000)
    check(page.is_hidden('#away'), 'and back')


def peq_editor(app, shots):
    page = app.page
    go(app, 'set')
    app.do(lambda p: p.click('[data-key=localPeq] [data-v="1"]'))
    app.do(lambda p: p.click('#dialog .main'), 900)
    go(app, 'peq')
    check(page.is_hidden('#peqReadOnly') and page.locator('#peqs option').count() == 3, 'the bank can be edited')
    app.do(lambda p: p.select_option('#peqs', '1'), 700)
    check(app.ask()['peq'] == 2, 'selecting the second local profile')
    app.do(lambda p: p.click('#peqFilters .add'))
    app.do(lambda p: (p.focus("#points .point"), p.keyboard.press("ArrowDown")))
    app.do(lambda p: (p.fill('#peqPreamp', '-3.5'), p.keyboard.press('Tab')), 2000)
    check(page.locator('#peqFilters .filter').count() == 1 and '3.5' in page.input_value('#peqPreamp'), 'filter and preamp survive a readback')
    app.do(lambda p: p.click('#peqMenu'))
    app.do(lambda p: p.click('#menu button:has-text("Rename")'))
    app.do(lambda p: (p.fill('#dialog input', 'Office'), p.keyboard.press('Enter')), 2000)
    check('Office' in page.locator('#peqs option:checked').inner_text(), 'the name survives a readback')
    snap(app, shots, 'peq-editor')
    with tempfile.TemporaryDirectory() as folder:
        preset = pathlib.Path(folder) / 'Export.txt'
        app.tell(f'!files {preset}')
        app.do(lambda p: p.click('#peqMenu'))
        app.do(lambda p: p.click('#menu button:has-text("Export")'))
        check(preset.exists() and '-3.5' in preset.read_text() and 'Filter:' in preset.read_text(), 'export keeps preamp')
        app.do(lambda p: p.click('#peqMenu'))
        app.do(lambda p: p.click('#menu button:has-text("Reset")'))
        app.do(lambda p: p.click('#dialog .main'), 2000)
        check(page.locator('#peqFilters .filter').count() == 0, 'reset clears the profile')
        app.do(lambda p: p.click('#peqImport'), 2100)
        check(page.locator('#peqFilters .filter').count() == 1 and '3.5' in page.input_value('#peqPreamp'), 'import restores the profile')
    check(not app.ask()['mistakes'], 'the simulated DAC accepted all editor commands')


def peq_original(app, shots):
    """Going back to a profile as it was before the first change, and from a backup."""
    page = app.page
    go(app, 'set')
    app.do(lambda p: p.click('[data-key=localPeq] [data-v="1"]'))
    app.do(lambda p: p.click('#dialog .main'), 900)
    backup = pathlib.Path(tempfile.mkdtemp(), 'Backup.zip')
    app.tell(f'!files {backup}')
    go(app, 'peq')
    first = app.ask()['peqs']
    app.do(lambda p: p.click('#peqFilters .add'))
    app.do(lambda p: p.fill('#peqFilters [data-field=g]', '-4.5'))
    app.do(lambda p: p.keyboard.press('Enter'), 500)
    changed = app.ask()['peqs']
    go(app, 'set')
    app.do(lambda p: p.click('[data-act="backup.save"]'), 500)
    check(page.inner_text('#note') == 'Saved as Backup.zip', page.inner_text('#note'))
    go(app, 'peq')
    app.do(lambda p: p.click('#peqMenu'))
    app.do(lambda p: p.click('#menu button:has-text("Restore original")'))
    snap(app, shots, 'peq-original')
    check(page.inner_text('#dialog h2') == 'Restore the original Local PEQ profile EQ1?', page.inner_text('#dialog h2'))
    app.do(lambda p: p.click('#dialog .main'), 900)
    check(changed != first and app.ask()['peqs'] == first and page.locator('#peqFilters .filter').count() == 0, 'as it was at first')
    go(app, 'set')
    app.do(lambda p: p.click('[data-act="backup.restore"]'), 500)
    app.do(lambda p: p.click('#dialog button:has-text("with Local PEQ")'), 900)
    check(app.ask()['peqs'] == changed, 'from the backup')
    go(app, 'peq')
    check(page.locator('#peqFilters .filter').count() == 1, 'and the page shows it')


def dx5(app, shots):
    """The page with a DX5 II, which has other settings and no Local PEQ."""
    page = app.page
    said = lambda at: app.ask()['dx5'][at]
    check(page.inner_text('#vol') == '40' and page.locator('#eqPick').is_visible(), 'Home')
    snap(app, shots, 'dx5-home')
    go(app, 'dac')
    check(page.locator('#p-dac .opt').count() == 29, f"every setting has a row: {page.locator('#p-dac .opt').count()}")
    app.do(lambda p: p.click('#p-dac [data-key=gain] [data-v="1"]'))
    app.do(lambda p: p.click('#p-dac [data-key=remote]'))
    app.do(lambda p: p.select_option('#p-dac [data-key=filter]', '5'), 700)
    check((said(13), said(22), said(18)) == (1, 1, 5), 'changed in the DAC')
    snap(app, shots, 'dx5-settings')
    go(app, 'rules')
    app.do(lambda p: p.click('#newRule'))
    app.do(lambda p: p.click('#ruleDialog [data-list=do] [data-add]'))
    names = page.locator('#menu button').all_text_contents()
    check('Polarity' in names and 'Local PEQ profile' not in names and 'Not on this DAC' not in names, f'actions for this DAC: {names}')
    app.do(lambda p: p.keyboard.press('Escape'))
    app.do(lambda p: p.keyboard.press('Escape'))
    go(app, 'set')
    check(page.locator('[data-key=localPeq]').count() == 0, 'no EQ mode to choose')
    check(not app.ask()['mistakes'], f"nothing wrong was sent: {app.ask()['mistakes']}")


dx5.dac = 'dx5'

TESTS = [pages, side, reasons, home, dac_settings, typed_values, fields, eq_profiles, impulse_response, local_peq, peq_profiles, peq_editor, peq_original, dx5, snapshots, together, rules, hotkeys, settings]

if __name__ == '__main__':
    main()
