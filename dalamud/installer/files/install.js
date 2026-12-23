// Installs the bundled plugin into Dalamud on macOS, offline. install.py and install.ps1 do the same.
// Dalamud's files are edited as text, one insertion each, so everything else in them stays as it was.
ObjC.import('Foundation');
ObjC.import('stdlib');

const NAME = 'FFXIVSpanishTranslationManager';
const LIST_TYPE = 'System.Collections.Generic.List`1[[Dalamud.Configuration.ThirdPartyRepoSettings, Dalamud]], System.Private.CoreLib';
const ENTRY_TYPE = 'Dalamud.Configuration.ThirdPartyRepoSettings, Dalamud';
const UTF8 = 4;
const LATIN1 = 5; // One character per byte: what is read is written back untouched.

const RED = 31, GREEN = 32, YELLOW = 33, BLUE = 94, GRAY = 90;

const app = Application.currentApplication();
app.includeStandardAdditions = true;
const files = $.NSFileManager.defaultManager;
const environment = name => ObjC.unwrap($.NSProcessInfo.processInfo.environment.objectForKey(name));
const quote = text => "'" + text.replace(/'/g, "'\\''") + "'";
const shell = (...words) => app.doShellScript(words.map(quote).join(' '));
const exists = path => files.fileExistsAtPath(path);

let messages;
let picture, glint; // The lines of banner.txt: ten of picture, then the glint.
let pinned; // With enough room, only what is below the crystal scrolls, so the glint can be repeated in place.

function read(path, encoding) {
  const text = ObjC.unwrap($.NSString.stringWithContentsOfFileEncodingError(path, encoding, $()));
  if (text === undefined) throw new Error('read ' + path);
  return text;
}

function write(path, text, encoding) {
  if (!$(text).writeToFileAtomicallyEncodingError(path, true, encoding, $())) throw new Error('write ' + path);
}

const quiet = environment('FFXIVES_QUIET') === '1';
const print = text => $.NSFileHandle.fileHandleWithStandardOutput.writeData($(text).dataUsingEncoding(UTF8));
const paint = (color, text) => '\x1b[' + color + 'm' + text + '\x1b[0m';
const wrap = text => text.replace(/(.{1,74})(?: |$)/g, '  $1\n');

// Repeats the glint every few seconds from another process, as reading the answer blocks this one.
const GLINT = `while sleep 4 && kill -0 $PPID; do
  for frame; do printf '\\0337\\033[12;1H%s\\0338' "$frame"; sleep 0.04; done
done`;

function ask(text) {
  print(text);
  const player = pinned && $.NSTask.launchedTaskWithLaunchPathArguments('/bin/bash', $(['-c', GLINT, 'bash', ...glint]));
  const line = $.NSFileHandle.fileHandleWithStandardInput.availableData;
  if (player) {
    player.terminate;
    player.waitUntilExit;
    print('\x1b7\x1b[2;1H' + picture.join('\n') + '\x1b8'); // It may have stopped halfway.
  }
  return ObjC.unwrap($.NSString.alloc.initWithDataEncoding(line, UTF8));
}

// Clears the screen and plays the crystal of banner.txt, one line at a time.
function banner(here, height) {
  if (quiet) return;
  const lines = read(here + '/banner.txt', UTF8).trimEnd().split('\n');
  [picture, glint, pinned] = [lines.slice(0, 10), lines.slice(10), height >= 20];
  print('\x1b[2J\x1b[H\n');
  for (const line of lines) {
    print(line + '\n');
    delay(0.04);
  }
  print((pinned ? '\x1b[13r\x1b[13;1H' : '\n') + '  ' + paint(GRAY, messages.title) + '\n\n');
}

// Runs an action behind an animated line, which ends with its outcome.
function step(key, action, detail = '') {
  if (quiet) return action();
  for (const frame of '\u00b7\u2022\u25cf\u2022\u00b7\u2022\u25cf\u2022') {
    print('\r  ' + paint(BLUE, frame) + ' ' + messages[key]);
    delay(0.06);
  }
  try {
    const result = action();
    print('\r  ' + paint(GREEN, '\u221a') + ' ' + messages[key] + '\n');
    if (detail) print('    ' + paint(GRAY, '\u2514 ' + detail) + '\n');
    return result;
  } catch (error) {
    print('\r  ' + paint(RED, '\u00d7') + ' ' + messages[key] + '\n');
    throw error;
  }
}

// Shows a message and, when it has a question, returns whether the answer was yes.
function show(key, color, detail = '') {
  if (quiet) {
    print(key + ' ' + detail + '\n');
    return false;
  }
  print('\n' + paint(color, wrap(messages[key])));
  if (detail) print('  ' + paint(GRAY, detail) + '\n');
  const question = messages[key + '?'];
  if (question) {
    const answer = ask('\n  ' + paint(BLUE, '>') + ' ' + question + ' ' + paint(GRAY, '(' + messages.choice + ')') + ' ');
    print('\n');
    // Nothing at all, not even a line break, means there is nobody to answer.
    return answer !== '' && !/^\s*n/i.test(answer);
  }
  if (key !== 'cancelled') ask('\n  ' + paint(GRAY, messages.exit) + ' ');
  return false;
}

// Dalamud reads its files only when the game starts, and writes its settings over whatever is there.
// The arguments carry the game's session: they are only searched here, never shown.
const isRunning = () => /ffxiv_dx11/.test(shell('ps', 'axww', '-o', 'command='));

function hasRepository(config) {
  const list = config.ThirdRepoList || [];
  return (Array.isArray(list) ? list : list.$values).some(item => item.Url === messages.repository && item.IsEnabled === true);
}

function addRepository(text) {
  const parse = json => JSON.parse(json.replace(/^\xef\xbb\xbf/, ''));
  if (hasRepository(parse(text))) return text;
  const entry = JSON.stringify({ $type: ENTRY_TYPE, Url: messages.repository, IsEnabled: true });
  const url = messages.repository.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  const disabled = new RegExp('\\{[^{}]*"Url"\\s*:\\s*"' + url + '"[^{}]*\\}').exec(text);
  const values = /"ThirdRepoList"\s*:\s*(?:\{\s*"\$type"\s*:\s*"[^"]*"\s*,\s*"\$values"\s*:\s*)?\[(?=\s*(\])?)/.exec(text);
  let result;
  if (disabled) {
    const enabled = disabled[0].replace(/("IsEnabled"\s*:\s*)false/, '$1true');
    result = text.slice(0, disabled.index) + enabled + text.slice(disabled.index + disabled[0].length);
  } else if (values) {
    const at = values.index + values[0].length;
    result = text.slice(0, at) + entry + (values[1] ? '' : ',') + text.slice(at);
  } else {
    // Dalamud reads the type of an object only when it comes first.
    const at = /^(?:\xef\xbb\xbf)?\s*\{(?:\s*"\$type"\s*:\s*"[^"]*"\s*,)?/.exec(text)[0].length;
    result = text.slice(0, at) + '"ThirdRepoList":{"$type":"' + LIST_TYPE + '","$values":[' + entry + ']},' + text.slice(at);
  }
  if (!hasRepository(parse(result))) throw new Error('ThirdRepoList');
  return result;
}

// The id Dalamud knows the installed plugin by, or nothing. It ties it to the user's collections.
function installedId(plugin) {
  if (!exists(plugin)) return undefined;
  for (const path of shell('find', plugin, '-name', NAME + '.json').split(/[\r\n]/)) {
    try {
      const manifest = JSON.parse(read(path, UTF8).replace(/^\ufeff/, ''));
      // Uninstalled from the game: Dalamud remembers that id as turned off.
      if (!manifest.ScheduledForDeletion && /^[\da-f]{8}(-[\da-f]{4}){3}-[\da-f]{12}$/i.test(manifest.WorkingPluginId)) {
        return manifest.WorkingPluginId;
      }
    } catch (error) {
      // Damaged: it is about to be replaced.
    }
  }
}

// Unpacks the plugin the way Dalamud's own installer leaves it, and returns its version.
function preparePlugin(here, staging, plugin) {
  const zip = shell('find', here, '-name', NAME + '-*.zip').split(/[\r\n]/)[0];
  shell('ditto', '-x', '-k', zip, staging);
  const path = staging + '/' + NAME + '.json';
  const manifest = JSON.parse(read(path, UTF8));
  const version = manifest.AssemblyVersion;
  if (manifest.InternalName !== NAME || !/^\d+(\.\d+){3}$/.test(version) || !exists(staging + '/' + NAME + '.dll')) {
    throw new Error(NAME + '.json');
  }
  // Where updates come from, and the id of this installation.
  manifest.InstalledFromUrl = messages.repository;
  manifest.WorkingPluginId = installedId(plugin) || shell('uuidgen').toLowerCase();
  write(path, JSON.stringify(manifest, null, 2), UTF8);
  return version;
}

// Prepares Dalamud, replacing the plugin when it is already there. Returns where the old one waits.
function install(here, root, config, undo) {
  const plugin = root + '/installedPlugins/' + NAME;
  const original = read(config, LATIN1);
  const updated = addRepository(original);
  // Beside installedPlugins: same disk, and out of what Dalamud scans.
  const staging = root + '/.' + NAME + '.ffxives.tmp';
  const old = root + '/.' + NAME + '.ffxives.old';
  shell('rm', '-rf', staging, old);
  try {
    const version = step('prepare', () => preparePlugin(here, staging, plugin));
    if (updated !== original) {
      shell('cp', '-p', config, config + '.ffxives.bak');
      undo.push(() => write(config, original, LATIN1));
      step('updates', () => write(config, updated, LATIN1));
    }
    step('copy', () => {
      if (exists(plugin)) shell('mv', plugin, old);
      undo.push(() => {
        shell('rm', '-rf', plugin);
        if (exists(old)) shell('mv', old, plugin);
      });
      shell('mkdir', '-p', plugin);
      shell('mv', staging, plugin + '/' + version);
    }, 'v' + version);
  } finally {
    shell('rm', '-rf', staging);
  }
  return old;
}

function main(here, height) {
  messages = Object.fromEntries(read(here + '/messages.txt', UTF8).trim().split(/\r?\n/).map(line => {
    const at = line.indexOf('=');
    return [line.slice(0, at), line.slice(at + 1)];
  }));
  banner(here, height);
  const root = environment('HOME') + '/Library/Application Support/XIV on Mac';
  if (!exists(root)) {
    if (show('missing', YELLOW)) app.openLocation(messages.launcher);
    return 1;
  }
  const config = [root + '/dalamudConfig.json', root + '/dalamudconfig.json'].find(exists);
  if (!config) {
    show('unused', YELLOW);
    return 1;
  }
  step('find', () => {}, root);
  while (step('closed', isRunning)) {
    if (!show('running', YELLOW)) {
      show('cancelled', GRAY);
      return 1;
    }
  }

  const undo = [];
  let old;
  try {
    old = install(here, root, config, undo);
  } catch (error) {
    // Whatever went wrong, the user gets their files back.
    undo.reverse().forEach(step => step());
    show('failed', RED, error.message);
    return 1;
  }
  try {
    shell('rm', '-rf', old);
  } catch (error) {
    // Harmless where it is, and the next run removes it.
  }
  if (show('done', GREEN)) app.openLocation(messages.guide);
  return 0;
}

function run(argv) {
  $.exit(main(argv[0], Number(argv[1])));
}
