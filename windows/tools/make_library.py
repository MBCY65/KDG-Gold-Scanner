# Собирает src/library.txt из открытых баз. Скачанные файлы читаются только как данные, код из них не выполняется.
#   python -X utf8 make_library.py --usb <папка с usb.ids> <library.txt>   - обновить в готовом файле только коды USB
#   python -X utf8 make_library.py <папка со скачанными файлами> <куда записать library.txt> [файл с примерами для проверки]
# Что скачать (имя файла - адрес):
#   ha_dhcp.py, ha_zc.py, ha_bt.py - github.com/home-assistant/core, homeassistant/generated: dhcp.py, zeroconf.py, bluetooth.py   (Apache 2.0)
#   ha_int.json                    - там же, integrations.json
#   html_title.xml, http_servers.xml, http_wwwauth.xml, ssh_banners.xml, dhcp_vendor_class.xml - github.com/rapid7/recog, xml     (BSD-2)
#   nord.json                      - github.com/nordicsemi/bluetooth-numbers-database, v1/company_ids.json                        (BSD-3)
#   ages.csv                       - github.com/runZeroInc/mac-tracker, data/mac-ages.csv                                         (MIT)
#   appledev.json                  - api.appledb.dev/device/main.json                                                             (MIT)
#   usb.ids                        - www.linux-usb.org/usb.ids                                                                    (BSD-3 или GPL, берём BSD-3)
import ast, collections, datetime, json, re, sys
import xml.etree.ElementTree as ET
from pathlib import Path

ONLY_USB = sys.argv[1] == '--usb'
if ONLY_USB: sys.argv.pop(1)
D = Path(sys.argv[1]); out = []; tests = []

def put(*f):
    f = [re.sub(r'[\t\r\n]+', ' ', str(x)).strip() for x in f]
    l = '\t'.join(f)
    if l not in seen: seen.add(l); out.append(l)
seen = set()

def data(name):
    r = {}
    for n in ast.parse((D / name).read_text(encoding='utf-8')).body:
        t = n.targets[0] if isinstance(n, ast.Assign) else n.target if isinstance(n, ast.AnnAssign) else None
        if isinstance(t, ast.Name) and n.value is not None: r[t.id] = ast.literal_eval(n.value)
    return r

def firm(s):
    s = re.sub(r'\s*\((formerly|previously)[^)]*\)', '', s, flags=re.I)
    return re.sub(r'(?i)[\s,]+(inc|corp|corporation|co|ltd|limited|llc|gmbh|ag|ab|a/s|as|oy|s\.?a\.?|b\.?v\.?|pte|pty|technology co|co\., ?ltd)\.?(?=$|[\s,])\.?,?', '', s).strip(' ,.') or s
def usb():
    v = ''; vn = ''
    for l in (D / 'usb.ids').read_text(encoding='utf-8', errors='replace').splitlines():
        if l.startswith('# List of known device classes') or re.match(r'^C [0-9a-f]{2} ', l): break
        m = re.match(r'^([0-9a-f]{4})  (.+)$', l)
        if m:
            v, vn = m.group(1).upper(), m.group(2); one = vn.split(' / ')
            if len(one) > 1 and one[0].split()[0] == one[1].split()[0]: vn = one[0]      # JMicron Technology / JMicron USA Technology
            put('K', v, firm(vn)); continue
        m = re.match(r'^\t([0-9a-f]{4})  (.+)$', l)
        if not m: continue
        code = v + ':' + m.group(1).upper()
        if re.search(r'(?i)receiver|wireless|dongle|2\.4 ?g|unifying|mouse|keyboard|gamepad|controller|headset', m.group(2)) and not re.search(r'(?i)802\.11|wi-?fi|wlan|network|adapter|bluetooth|host controller|usb controller|card reader|lan\b', m.group(2)):
            put('U', code, m.group(2), firm(vn))
        elif not re.match(r'(?i)^(usb|high|full|speed|[\d.]|ports?|generic|internal|[\s-])*hub$', m.group(2).strip()):      # просто "Hub" Windows скажет на языке человека
            put('P', code, m.group(2))

if ONLY_USB:
    f = Path(sys.argv[2]); keep = [l for l in f.read_text(encoding='utf-8').splitlines() if l[:2] not in ('U\t', 'P\t', 'K\t')]
    usb(); f.write_text('\n'.join(keep + out) + '\n', encoding='utf-8', newline='\n'); print(collections.Counter(l[0] for l in out)); sys.exit()

def glob(s):
    """Шаблон имени Home Assistant -> регулярное выражение."""
    o = ''; i = 0
    while i < len(s):
        c = s[i]
        if c == '*': o += '.*'
        elif c == '?': o += '.'
        elif c == '[':
            j = s.index(']', i + 2); o += s[i:j + 1]; i = j
        elif c in '(|)': o += c
        else: o += re.escape(c)
        i += 1
    return '^' + o + '$'

# ---------- Home Assistant: вид техники по названию дополнения. Чего здесь нет, то в базу не попадает ----------
KINDS = {
 'умный свет': 'aidot elgato flux_led lifx nanoleaf twinkly wiz wled yeelight trimlight lunatone sunricher_dali avea led_ble kulersky hue_ble casper_glow',
 'центр умного дома': 'hue bosch_shc control4 hunterdouglas_powerview lutron_caseta smartthings somfy_mylink overkiz bond broadlink homee isy994 insteon harmony tradfri hive nobo_hub xiaomi_aqara verisure simplisafe abode elkm1 elmax smlight zha wmspro',
 'датчик': 'airgradient airq airthings altruist awair haven_iaq nam ruuvi_gateway guardian flume airthings_ble aranet bluemaestro govee_ble inkbird moat mopeka qingping ruuvitag_ble sensirion_ble sensorpro sensorpush thermobeacon thermopro tilt_ble medcom_ble droplet',
 'умная розетка или выключатель': 'shelly mystrom wemo dlink deako wilight systemnexa2',
 'термостат или отопление': 'airobot ecobee tado lyric nexia nuheat radiotherm sensibo incomfort bsblan guntamatic palazzetti stiebel_eltron touchline vicare fumis hr_energy_qube my_pv eq3btsmart eurotronic_cometblue plugwise toon escea intellifire',
 'кондиционер': 'actron_air airzone daikin gree midea electrasmart izone mitsubishi_comfort',
 'вентиляция или вентилятор': 'baf duco flow_it modern_forms prana snooz fjaraskupan',
 'очиститель воздуха': 'rabbitair',
 'ворота или гараж': 'aladdin_connect gogogate2 tailwind',
 'умный замок': 'august yale loqed nuki dormakaba_dkey iseo_argo_ble schlage yalexs_ble',
 'видеодомофон': 'doorbird',
 'камера': 'axis blink reolink imou ring',
 'робот-пылесос': 'roborock romy roomba',
 'садовая техника': 'hydrawise rachio rainmachine gardena_bluetooth husqvarna_automower_ble melnor',
 'техника для бассейна или сауны': 'balboa hotspring iaqualink pooldose screenlogic steamist tolo vistapool',
 'солнечная станция или накопитель': 'bluetti_modbus e3dc enphase_envoy fronius goalzero homevolt imeon_inverter indevolt powerwall sma solaredge solaredge_modbus solarman victron_gx victron_ble',
 'зарядка электромобиля': 'lektrico nrgkick openevse peblar technove tesla_wall_connector besen exicom_spin_ble',
 'счётчик энергии': 'earn_e_p1 emonitor energieleser homewizard iometer powerfox powersensor_au pure_energie rainforest_eagle sense smappee wattwaechter',
 'крупная бытовая техника': 'home_connect liebherr miele whirlpool lg_thinq',
 'мелкая бытовая техника': 'lamarzocco vesync chef_iq probe_plus togrill',
 'колонка или саундбар': 'bang_olufsen devialet sonos soundtouch yoto',
 'сетевой аудиоплеер': 'bluesound cambridge_audio linkplay squeezebox volumio',
 'ресивер или усилитель': 'heos russound_rio',
 'телевизор': 'braviatv philips_js samsungtv vizio',
 'приставка PlayStation': 'playstation_network',
 'приставка Xbox': 'xbox',
 'принтер': 'brother',
 '3D-принтер': 'octoprint prusalink',
 'точка Wi-Fi': 'unifi_discovery',
 'сетевое оборудование': 'qnap_qsw teltonika',
 'IP-телефон': 'obihai',
 'весы или медприбор': 'withings okok_scale acaia',
 'электрощётка': 'oralb',
 'устройство умного дома': 'blebox esphome tuya knocki motion_blinds motionmount velux slide_local lookin litterrobot sleepiq trmnl lametric busybar harbor eheimdigital switchbot motionblinds_ble keymitt_ble flic_button idasen_desk fyta',
 'сервер умного дома': 'deconz zwave_js',
 'домашний сервер': 'plex music_assistant',
 'медиаплеер Kodi': 'kodi',
 'сигнализация': 'bosch_alarm',
}
# Марка для показа: чужие подробности в названии дополнения не нужны
BRAND = {'hue': 'Philips Hue', 'hue_ble': 'Philips Hue', 'esphome': 'ESPHome', 'flux_led': 'Magic Home', 'braviatv': 'Sony', 'samsungtv': 'Samsung', 'philips_js': 'Philips', 'vizio': 'VIZIO', 'brother': 'Brother', 'playstation_network': '',
 'xbox': '', 'kodi': '', 'unifi_discovery': 'Ubiquiti', 'qnap_qsw': 'QNAP', 'roomba': 'iRobot', 'lyric': 'Honeywell', 'heos': 'Denon', 'lg_thinq': 'LG', 'elgato': 'Elgato', 'dlink': 'D-Link', 'wemo': 'Belkin WeMo', 'home_connect': 'Bosch, Siemens, Neff',
 'whirlpool': 'Whirlpool', 'smlight': 'SMLIGHT', 'august': 'August', 'yale': 'Yale', 'roborock': 'Roborock', 'nexia': 'Trane', 'volumio': 'Volumio', 'squeezebox': 'Squeezebox', 'octoprint': 'OctoPrint', 'prusalink': 'Prusa', 'plex': 'Plex', 'zha': '',
 'music_assistant': 'Music Assistant', 'zwave_js': 'Z-Wave', 'deconz': 'deCONZ', 'tradfri': 'IKEA', 'hive': 'Hive', 'sma': 'SMA', 'playstation': '', 'xiaomi_aqara': 'Xiaomi', 'smartthings': 'SmartThings', 'soundtouch': 'Bose', 'energieleser': '',
 'gree': 'Gree', 'daikin': 'Daikin', 'balboa': 'Balboa', 'vicare': 'Viessmann', 'withings': 'Withings', 'bluesound': 'Bluesound', 'insteon': 'Insteon', 'gardena_bluetooth': 'Gardena', 'husqvarna_automower_ble': 'Husqvarna', 'govee_ble': 'Govee',
 'switchbot': 'SwitchBot', 'airthings_ble': 'Airthings', 'ruuvitag_ble': 'Ruuvi', 'sensirion_ble': 'Sensirion', 'victron_ble': 'Victron', 'motionblinds_ble': 'Motionblinds', 'yalexs_ble': 'Yale', 'idasen_desk': 'IKEA', 'led_ble': '', 'eq3btsmart': 'eQ-3',
 'bosch_alarm': 'Bosch', 'bosch_shc': 'Bosch', 'okok_scale': '', 'earn_e_p1': '', 'solaredge_modbus': 'SolarEdge', 'motion_blinds': 'Motionblinds', 'onvif': '', 'keymitt_ble': 'MicroBot', 'velux': 'Velux', 'linkplay': 'WiiM или другая с модулем Linkplay',
 'hr_energy_qube': 'Qube', 'miele': 'Miele', 'powersensor_au': 'Powersensor', 'fyta': 'FYTA', 'avea': 'Elgato', 'casper_glow': 'Casper', 'exicom_spin_ble': 'Exicom', 'iseo_argo_ble': 'ISEO', 'medcom_ble': 'Medcom', 'tilt_ble': 'Tilt'}
kind = {d: k for k, l in KINDS.items() for d in l.split()}
names = {}
def walk(d):
    for k, v in d.items():
        if isinstance(v, dict):
            if v.get('name'): names[k] = v['name']
            walk(v.get('integrations', {}))
walk(json.loads((D / 'ha_int.json').read_text(encoding='utf-8'))['integration'])
brand = lambda d: BRAND.get(d, names.get(d, ''))

HOST_ONLY_NO = {'target', 'connect', 'hub*', 'st*', 'samsung-*'}      # слишком общие имена, годятся только вместе с началом MAC
for e in data('ha_dhcp.py')['DHCP']:
    d = e['domain']; h = e.get('hostname', ''); m = e.get('macaddress', '').rstrip('*').upper()
    if d not in kind or not h and not m: continue
    if d == 'lg_thinq' and not h: continue      # LG Innotek выпускает модули для разных видов устройств
    if h and not m and (h in HOST_ONLY_NO or len(re.sub(r'\[[^]]*\]|[*?]', '', h)) < 4): continue
    put('N' if h else 'M', glob(h) if h else '', m, kind[d], brand(d), '', 'Home Assistant')

Z = data('ha_zc.py')
COMMON = {'_http', '_https', '_ssh', '_api', '_ipp', '_ipps', '_printer', '_hap', '_airplay', '_googlecast', '_matter', '_matterc', '_workstation', '_meshcop', '_miio', '_ship', '_easylink', '_amzn-alexa', '_ws', '_daap', '_nut', '_homekit',
          '_axis-video', '_lutron', '_sideplay', '_androidtvremote2', '_uzg-01', '_xzg', '_czc', '_wyoming', '_voice-support', '_system-bridge', '_kiosker', '_esphomelib'}
for t, l in Z['ZEROCONF'].items():
    s = t.split('.')[0].lower(); ds = {e['domain'] for e in l if e['domain'] in kind}
    if s in COMMON or len(ds) != 1 or any('name' in e or 'properties' in e for e in l): continue
    d = ds.pop(); put('S', s, '', kind[d], brand(d), '', 'Home Assistant')
put('S', '_esphomelib', '', 'устройство умного дома', 'ESPHome', '', 'Home Assistant')
put('S', '_lutron', '', 'центр умного дома', 'Lutron', '', 'Home Assistant')
put('S', '_axis-video', '', 'камера или видеодомофон', '', '', 'Home Assistant')
for k, e in Z['HOMEKIT'].items():
    d = e['domain'] if e['domain'] != 'roku' else ''
    if d in kind and d != 'zwave_me' or d == 'netatmo': put('H', k.rstrip('*'), '', kind.get(d, 'датчик'), brand(d), '', 'Home Assistant')
for e in data('ha_bt.py')['BLUETOOTH']:
    d = e['domain']; n = e.get('local_name', '')
    if d in kind and n and len(re.sub(r'\[[^]]*\]|[*?]', '', n)) >= 4: put('B', glob(n), '', kind[d], brand(d), '', 'Home Assistant')

# ---------- Recog: страницы, веб-серверы, вход, SSH, класс DHCP ----------
DEV = {'Switch': 'коммутатор', 'Router': 'роутер', 'Broadband Router': 'роутер', 'Cable Modem': 'роутер или модем', 'DSL Modem': 'роутер или модем', 'WAP': 'точка Wi-Fi', 'Wireless Controller': 'контроллер Wi-Fi', 'IP Camera': 'камера', 'Web cam': 'камера',
 'Web Cam': 'камера', 'DVR': 'камера или видеорегистратор', 'Printer': 'принтер', 'Multifunction Device': 'принтер', 'Print Server': 'принт-сервер', 'Scanner': 'сканер документов', 'NAS': 'NAS-хранилище', 'Storage': 'хранилище данных', 'VoIP': 'IP-телефон',
 'VoIP Gateway': 'телефонный шлюз', 'Firewall': 'межсетевой экран', 'VPN': 'межсетевой экран', 'Security Appliance': 'межсетевой экран', 'Lights Out Management': 'пульт управления сервером', 'Power Device': 'ИБП или управляемая розетка', 'UPS': 'ИБП',
 'Video Conferencing': 'видеосвязь', 'Media Server': 'медиасервер', 'Media Player': 'медиаплеер', 'Network Audio': 'сетевой аудиоплеер', 'Smart TV': 'телевизор', 'KVM': 'KVM-консоль', 'Hypervisor': 'сервер виртуальных машин', 'Building Automation': 'автоматика здания',
 'Access Control': 'контроль доступа', 'Laptop': 'компьютер', 'Desktop': 'компьютер', 'Thin Client': 'компьютер', 'Video Encoder': 'видеокодер', 'Audio Encoder': 'аудиокодер', 'Ethernet Adapter': 'сетевой адаптер', 'Device Server': 'сетевой адаптер',
 'Industrial Control': 'промышленный контроллер', 'Game Console': 'игровая приставка', 'Thermostat': 'термостат или отопление', 'Network Management Device': 'сетевое оборудование', 'Web Proxy': 'сетевое оборудование', 'Load Balancer': 'сетевое оборудование'}
FILES = {'html_title': 'T', 'http_servers': 'W', 'http_wwwauth': 'R', 'ssh_banners': 'X', 'dhcp_vendor_class': 'V'}
skipped = collections.Counter()
for f, code in FILES.items():
    for x in ET.parse(D / (f + '.xml')).getroot().iter('fingerprint'):
        p = {e.get('name'): (e.get('value') if e.get('pos') == '0' else '$' + e.get('pos')) for e in x.iter('param')}
        dev = p.get('hw.device') or p.get('os.device') or ''; ven = p.get('hw.vendor') or (p.get('os.vendor') if dev else '') or ''
        mod = p.get('hw.product') or p.get('hw.model') or p.get('hw.family') or ''
        k = DEV.get(dev, '')
        if not k or ven.startswith('$') or '{' in mod: skipped[f, dev if not k else 'марка из текста'] += 1; continue
        rx = x.get('pattern').replace('.nbsp;', r'\s').replace('&nbsp;', r'\s')
        rx = re.sub(r'(?<!\\)\\_', '_', rx)      # .NET не знает такого экранирования
        fl = x.get('flags') or ''
        if 'ICASE' in fl: rx = '(?i)' + rx
        if len(rx) < 8: skipped[f, 'короткий'] += 1; continue
        put(code, rx, '', k, ven, mod, 'Recog')
        for e in x.iter('example'):
            if e.text and not e.get('_encoding') and not e.get('_filename') and len(e.text) <= 80 and ';' not in e.text and code != 'R': tests.append('\t'.join([code, e.text.strip(), k, ven]))

# ---------- Bluetooth: производитель по коду ----------
for x in json.loads((D / 'nord.json').read_text(encoding='utf-8')): put('C', '%04X' % x['code'], firm(x['name']))

# ---------- Apple: код модели -> название ----------
apple = {}
for x in json.loads((D / 'appledev.json').read_text(encoding='utf-8')):
    if 'Unreleased' in x['name'] or x['type'] in ('Software', 'Simulator', 'SDK'): continue
    for i in x['identifier']:
        if re.match(r'^(Mac|MacBook|MacBookAir|MacBookPro|MacBookNeo|Macmini|MacPro|iMac|iMacPro|iPhone|iPad|iPod|AppleTV|AudioAccessory|AudioAccessorySingle|Watch|RealityDevice)\d+,\d+$', i): apple.setdefault(i, []).append(x['name'])
for i, l in sorted(apple.items()):
    l = [n.replace(' (China Mainland)', '').replace(' (Store Display Model)', '') for n in l]; u = list(dict.fromkeys(l))
    n = u[0] if len(u) == 1 else re.sub(r'\s*\([^()]*$', '', u[0]) if len({re.sub(r'\s*\(.*', '', q) for q in u}) == 1 else ''
    if len(u) > 1 and n: n = re.sub(r'\s*\(.*', '', u[0])
    if n: put('A', i, n)

# ---------- USB: U - приёмники и устройства ввода (код, название, производитель), P - все остальные устройства, K - производители по началу кода ----------
usb()

# ---------- с какого года выдаётся начало MAC. Дни, когда в историю разом попали тысячи старых записей, года не говорят ----------
a = [l.strip().split(',') for l in (D / 'ages.csv').read_text().splitlines() if l.count(',') == 2]
bulk = {d for d, n in collections.Counter(x[1] for x in a).items() if n >= 200}; years = collections.defaultdict(list)
for pfx, d, _ in a:
    h, bits = pfx.split('/')
    if d not in bulk and int(d[:4]) >= 2009 and bits in ('24', '28', '36'): years[int(d[:4])].append(h[:int(bits) // 4].upper())
for y in sorted(years): put('Y', y, ' '.join(sorted(years[y])))

Path(sys.argv[2]).write_text('#' + datetime.date.today().isoformat() + '\n' + '\n'.join(out) + '\n', encoding='utf-8', newline='\n')
if len(sys.argv) > 3: Path(sys.argv[3]).write_text('\n'.join(tests) + '\n', encoding='utf-8', newline='\n')
print('строк', len(out), collections.Counter(l[0] for l in out)); print('дни с массовой загрузкой', len(bulk)); print('не взято из Recog', sum(skipped.values()), skipped.most_common(12))
print('дополнения Home Assistant без вида', sorted({e['domain'] for e in data('ha_dhcp.py')['DHCP']} - set(kind))[:40]); print('вид без такого дополнения', sorted(set(kind) - set(names)))
