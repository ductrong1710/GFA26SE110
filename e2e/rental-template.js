import { writeFile, readFile } from 'node:fs/promises'
import { expect } from '@playwright/test'
import { execFileSync } from 'node:child_process'
import { assertIsolatedApi } from './test-isolation.js'

// Edit the downloaded package in the per-test output folder, preserving all seven controls.
export function edit(file, values) {
  execFileSync('pwsh', ['-NoProfile', '-NonInteractive', '-Command', `
    $ErrorActionPreference = 'Stop'
    $zip = [IO.Compression.ZipFile]::Open($env:TEST_DOCX, 'Update')
    try {
      $entry = $zip.GetEntry('word/document.xml')
      $xml = [xml]::new()
      $xml.PreserveWhitespace = $true
      $stream = $entry.Open()
      $xml.Load($stream)
      $stream.Dispose()
      $ns = [Xml.XmlNamespaceManager]::new($xml.NameTable)
      $ns.AddNamespace('w', 'http://schemas.openxmlformats.org/wordprocessingml/2006/main')
      foreach ($field in ($env:TEST_FIELDS | ConvertFrom-Json).PSObject.Properties) {
        $control = $xml.SelectSingleNode("//w:sdt[w:sdtPr/w:tag[@w:val='$($field.Name)']]", $ns)
        $control.SelectSingleNode('.//w:t', $ns).InnerText = $field.Value
      }
      $entry.Delete()
      $out = $zip.CreateEntry('word/document.xml').Open()
      $xml.Save($out)
      $out.Dispose()
    } finally { $zip.Dispose() }
  `], { windowsHide: true, env: { ...process.env, TEST_DOCX: file, TEST_FIELDS: JSON.stringify(values) } })
}

export async function ensureRentalTemplate(request, api, admin, info) {
  await assertIsolatedApi(api)
  const path = api + '/api/electronic-rentals/terms'
  const headers = { Authorization: 'Bearer ' + admin.accessToken }
  const current = await request.get(path, { headers })
  expect(current.ok()).toBe(true)
  if ((await current.json()).data) return
  const file = info.outputPath('initial.docx')
  const download = await request.get(path + '/import/template', { headers })
  expect(download.ok()).toBe(true)
  await writeFile(file, await download.body())
  edit(file, { sf_company: 'SmartFarm', sf_address: 'Cần Thơ', sf_tax_id: '1234567890',
    sf_representative: 'Đại diện kiểm thử', sf_contact: 'admin@example.test' })
  const multipart = { file: { name: 'initial.docx', mimeType: 'application/octet-stream', buffer: await readFile(file) } }
  const preview = await request.post(path + '/import/preview', { headers, multipart })
  expect(preview.ok()).toBe(true)
  const data = (await preview.json()).data
  expect(data.currentTermsVersionId).toBe(0)
  const result = await request.post(path + '/import/publish', { headers, multipart: {
    ...multipart, sourceSha256: data.sourceSha256, expectedTermsVersionId: '0',
    expectedDepositPolicyVersionId: String(data.currentDepositPolicyVersionId),
  } })
  expect(result.ok()).toBe(true)
}
