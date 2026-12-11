#pragma once
#include <Arduino.h>

static const char SETUP_PAGE[] PROGMEM = R"HTML(<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>SmartFarm device setup</title><style>
*{box-sizing:border-box}body{font:1rem/1.5 system-ui,sans-serif;margin:0;background:#f3f6f2;color:#182a20}
main{max-width:38rem;margin:auto;padding:1.5rem}h1{line-height:1.2}fieldset{border:1px solid #758478;border-radius:.5rem;padding:1rem;margin-block:1.25rem}
legend{font-weight:700}label{display:block;margin-block-start:1rem}input,button{font:inherit;min-height:48px;width:100%;padding:.65rem;border:1px solid #66776a;border-radius:.3rem}
input{background:white;color:#182a20}input[readonly]{background:#e5ebe5}button{background:#205b36;color:white;margin-block-start:1rem;cursor:pointer}
:focus-visible{outline:3px solid #0759ce;outline-offset:3px}input:user-invalid{border:2px solid #a62424}.note{padding:1rem;background:#fff3cd;border-radius:.4rem}small{display:block}
#status{white-space:pre-wrap}button:disabled{opacity:.65;cursor:wait}
</style></head><body><main><h1>SmartFarm device setup</h1>
<p>Connect to this device's setup Wi-Fi, then open <strong>http://192.168.4.1</strong>. The setup window closes after 10 minutes.</p>
<p class="note">This Wi-Fi network is open. Setup information travels without encryption. Configure the device in a trusted location.</p>
<p id="mode">Loading device settings...</p><noscript>JavaScript is required to securely submit this local setup form.</noscript>
<section aria-labelledby="quickTitle"><h2 id="quickTitle">Quick Setup</h2>
<p>Paste the JSON copied from SmartFarm. Preview validates it on this device without saving. Existing devices still require the current device secret below.</p>
<label for="bootstrap">SmartFarm configuration JSON</label><textarea id="bootstrap" rows="5" maxlength="2048" autocomplete="off" autocapitalize="none" spellcheck="false" style="width:100%;font:inherit" aria-describedby="quickHelp"></textarea>
<p id="quickHelp">JSON contains secrets. The pasted text is cleared after preview; secret fields remain masked.</p>
<button id="preview" type="button">Preview Quick Setup</button><p id="quickPreview" role="status"></p></section>
<details><summary>Manual Setup</summary><p>Use the fields below to enter or review settings manually.</p></details>
<form id="setup" action="/api/setup/settings" method="post" autocomplete="on">
<fieldset><legend>Device identity</legend><p>All identity fields are required. Identity is locked after first save to preserve stored measurements.</p>
<label for="deviceCode">Device code (required)</label><input id="deviceCode" name="deviceCode" required maxlength="64" autocapitalize="none" autocorrect="off" spellcheck="false">
<label for="nodeId">Node ID (required)</label><input id="nodeId" name="nodeId" type="number" min="1" max="2147483647" step="1" required>
<label for="farmId">Farm ID (required)</label><input id="farmId" name="farmId" type="number" min="1" max="2147483647" step="1" required>
<label for="zoneId">Zone ID (required)</label><input id="zoneId" name="zoneId" type="number" min="1" max="2147483647" step="1" required></fieldset>
<fieldset><legend>Gateway connection</legend>
<label for="gatewaySsid">Gateway Wi-Fi name (required)</label><input id="gatewaySsid" name="gatewaySsid" required maxlength="32" autocapitalize="none" autocorrect="off" spellcheck="false">
<label for="gatewayBaseUrl">Gateway base URL (required)</label><input id="gatewayBaseUrl" name="gatewayBaseUrl" type="url" required maxlength="192" placeholder="http://192.168.4.1" autocapitalize="none" autocorrect="off" spellcheck="false">
<label for="gatewayPassword">Gateway Wi-Fi password (8–63 characters)</label><input id="gatewayPassword" name="gatewayPassword" type="password" autocomplete="new-password" minlength="8" maxlength="63" aria-describedby="secretHelp"></fieldset>
<fieldset><legend>Device credentials</legend><p id="secretHelp">Secrets are never displayed. On an existing device, leave password and secret fields blank to keep their current values. On first setup, enter all three credentials. Provisioning secret must differ from the device secret and Wi-Fi password.</p>
<label for="deviceSecret">Device secret (1–128 printable characters)</label><input id="deviceSecret" name="deviceSecret" type="password" autocomplete="new-password" maxlength="128" aria-describedby="secretHelp">
<label for="provisioningSecret">Provisioning secret (32–128 printable characters)</label><input id="provisioningSecret" name="provisioningSecret" type="password" autocomplete="new-password" minlength="32" maxlength="128" aria-describedby="secretHelp">
<div id="authorize" hidden><label for="currentDeviceSecret">Current device secret (required to authorize changes)</label><input id="currentDeviceSecret" name="currentDeviceSecret" type="password" autocomplete="current-password" maxlength="128"></div>
<button id="reveal" type="button" aria-pressed="false">Show entered passwords and secrets</button></fieldset>
<p id="status" role="status" tabindex="-1"></p><button id="save" type="submit">Save and restart device</button></form></main>
<script>
'use strict';
const form=document.getElementById('setup'),status=document.getElementById('status'),button=document.getElementById('save');
let token='', configured=false;
const fields=['deviceCode','nodeId','farmId','zoneId','gatewaySsid','gatewayBaseUrl'];
const secretFields=['gatewayPassword','deviceSecret','provisioningSecret','currentDeviceSecret'];
function message(text){status.textContent=text;status.focus();}
document.getElementById('reveal').addEventListener('click',function(){const show=this.getAttribute('aria-pressed')!=='true';this.setAttribute('aria-pressed',String(show));this.textContent=show?'Hide entered passwords and secrets':'Show entered passwords and secrets';secretFields.forEach(k=>form.elements[k].type=show?'text':'password');});
fetch('/api/setup/settings',{cache:'no-store'}).then(async response=>{if(!response.ok)throw new Error();return response.json();}).then(data=>{
 token=data.csrfToken;configured=data.configured;
 fields.forEach(k=>{form.elements[k].value=data[k]||'';});
 ['deviceCode','nodeId','farmId','zoneId'].forEach(k=>{form.elements[k].readOnly=data.configured;});
 document.getElementById('mode').textContent=data.configured?'Update gateway connection or rotate credentials. Device identity is locked.':'Enter the identity and credentials assigned to this node.';
 document.getElementById('authorize').hidden=!data.configured;form.elements.currentDeviceSecret.required=data.configured;
 ['gatewayPassword','deviceSecret','provisioningSecret'].forEach(k=>{form.elements[k].required=!data.configured;});
}).catch(()=>message('Could not load settings. Reconnect to the setup Wi-Fi and reload this page.'));
document.getElementById('preview').addEventListener('click',async()=>{
 const input=document.getElementById('bootstrap');
 try{
  if(!token)throw new Error('Load device settings first.');
  if(new TextEncoder().encode(input.value).length>2048)throw new Error('JSON must not exceed 2048 bytes.');
  const data=JSON.parse(input.value),keys=fields.concat(secretFields.slice(0,3));
  if(!data||Array.isArray(data)||data.schemaVersion!==1||Object.keys(data).length!==10||keys.some(k=>!(k in data)))throw new Error('Expected schemaVersion 1 and the nine bootstrap fields.');
  if(configured&&['deviceCode','nodeId','farmId','zoneId'].some(k=>String(data[k])!==form.elements[k].value))throw new Error('Device identity is locked.');
  data.currentDeviceSecret=form.elements.currentDeviceSecret.value;
  const response=await fetch('/api/setup/preview',{method:'POST',headers:{'Content-Type':'application/json','X-Setup-Token':token},body:JSON.stringify(data)});
  const result=await response.json();if(!response.ok)throw new Error(result.errorCode);
  keys.forEach(k=>{form.elements[k].value=data[k];});input.value='';
  secretFields.forEach(k=>{form.elements[k].type='password';});
  document.getElementById('reveal').setAttribute('aria-pressed','false');
  document.getElementById('reveal').textContent='Show entered passwords and secrets';
  document.getElementById('quickPreview').textContent='Validated: '+data.deviceCode+' / node '+data.nodeId+' / farm '+data.farmId+' / zone '+data.zoneId+'. Review the fields below, then Save.';
  message('Preview passed. Nothing has been saved.');
 }catch(error){message('Quick Setup: '+(error instanceof SyntaxError?'Invalid JSON.':error.message));}
});
form.addEventListener('submit',async event=>{
 event.preventDefault();if(!token){message('Settings are not loaded. Reload this page before saving.');return;}
 const data={schemaVersion:1};fields.concat(secretFields).forEach(k=>{data[k]=form.elements[k].value;});
 ['nodeId','farmId','zoneId'].forEach(k=>{data[k]=Number(data[k]);});
 button.disabled=true;
 try{const response=await fetch('/api/setup/settings',{method:'POST',headers:{'Content-Type':'application/json','X-Setup-Token':token},body:JSON.stringify(data)});const result=await response.json();
 if(!response.ok){message('Settings were not saved: '+result.errorCode+'. Check your entries and try again.');button.disabled=false;return;}
 secretFields.forEach(k=>{form.elements[k].value='';});token='';message('Saved. The device is restarting and setup Wi-Fi will close. Reconnect your phone to its normal network.');
 }catch{message('No confirmation received. Reconnect and check the device before retrying.');button.disabled=false;}
});
</script></body></html>)HTML";
