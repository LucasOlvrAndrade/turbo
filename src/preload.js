const { contextBridge, ipcRenderer } = require('electron');

const call = (channel) => (...args) => ipcRenderer.invoke(channel, ...args);

contextBridge.exposeInMainWorld('turbo', {
  info: call('sys:info'),
  metrics: call('sys:metrics'),
  isAdmin: call('sys:isAdmin'),
  elevate: call('sys:elevate'),
  getSettings: call('settings:get'),
  setSettings: call('settings:set'),
  restorePoint: call('sys:restorePoint'),
  firmware: call('sys:firmware'),
  openRestore: call('sys:openRestore'),
  rebootFirmware: call('sys:rebootFirmware'),
  tweaks: call('tweaks:list'),
  applyTweak: call('tweaks:apply'),
  revertTweak: call('tweaks:revert'),
  cleanScan: call('clean:scan'),
  cleanRun: call('clean:run'),
  startupList: call('startup:list'),
  startupToggle: call('startup:toggle'),
  appxList: call('appx:list'),
  appxRemove: call('appx:remove'),
  essentials: call('apps:list'),
  installApp: call('apps:install'),
  onInstallProgress: (fn) => ipcRenderer.on('apps:progress', (_e, data) => fn(data)),
  drivers: call('drivers:list'),
  driverSearch: call('drivers:search'),
  open: call('open:external'),
});
