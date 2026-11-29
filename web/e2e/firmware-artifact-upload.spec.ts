import { createHash } from 'node:crypto'
import { expect, test } from '@playwright/test'
import { signIn } from './auth'

test('uploads a matching artifact and approves the exact scheduled job without transferring code', async ({ page, baseURL }) => {
  if (!baseURL) throw new Error('A local fixture origin is required.')
  const origin = new URL(baseURL).origin
  const token = 'fixture-artifact-admin', packageId = 'fixture-package', artifactId = 'fixture-artifact', phoneId = 'fixture-phone'
  const bytes = Buffer.from(Array.from({ length: 4096 }, (_, index) => index % 251)), digest = createHash('sha256').update(bytes).digest('hex')
  const endpoint = `/api/firmware/packages/${packageId}`
  const jobEndpoint = '/api/firmware/jobs/fixture-job'
  let uploaded = false, prepared = false, simulated = false, approved = false, retryClaimed = false, liveRequests = 0
  const pkg = { id: packageId, name: 'Fixture package', versionLabel: 'A001', artifactChecksumHex: digest, artifactSizeBytes: bytes.length,
    metadataJson: '{}', hardwareValidationNotice: 'Fixture policy', targets: [], rules: [] }
  await page.route('**/*', async route => {
    const request = route.request(), url = new URL(request.url())
    if (url.origin !== origin) return route.abort()
    if (!url.pathname.startsWith('/api/')) return route.continue()
    if (url.pathname === '/api/auth/login') return route.fulfill({ json: { token, role: 'Admin', displayName: 'Fixture admin' } })
    if (request.headers().authorization !== `Bearer ${token}`) return route.fulfill({ status: 401 })
    if (url.pathname === '/api/operator/dashboard') return route.fulfill({ json: { terminalsByStatus: [], activeCraftSessions: 0,
      openNccSessions: 0, failedDownloads: 0, uploadAlerts: { failed: 0, quarantined: 0 } } })
    if (url.pathname === '/api/firmware/execution-policy') return route.fulfill({ json: { allowLiveFlashing: true, liveDlaEnabled: true,
      transportMode: 'simulation', liveTransportConfigured: false, incomingCodeServerConfigured: true, incomingCodeServerListening: true, hardwareValidationNotice: 'Fixture policy' } })
    if (url.pathname === endpoint) return route.fulfill({ json: { ...pkg, primaryArtifactId: uploaded ? artifactId : null,
      artifacts: uploaded ? [{ id: artifactId, kind: 'primary', sha256Hex: digest, sizeBytes: bytes.length, storageRef: 'firmware/fixture.bin', payloadPresent: true }] : [] } })
    if (url.pathname === `${endpoint}/artifacts/upload`) {
      expect(request.method()).toBe('POST')
      expect(request.headers()['content-type']).toBe('application/octet-stream')
      expect(request.postDataBuffer()).toEqual(bytes); uploaded = true
      return route.fulfill({ status: 201, json: { id: artifactId, sha256Hex: digest, sizeBytes: bytes.length, payloadPresent: true } })
    }
    if (url.pathname === '/api/firmware/packages') return route.fulfill({ json: [pkg] })
    if (url.pathname === '/api/terminals') return route.fulfill({ json: [{ id: phoneId, displayName: 'Fixture phone' }] })
    if (url.pathname === '/api/firmware/jobs') return route.fulfill({ json: prepared ? [{ id: 'fixture-job', terminalId: phoneId, firmwarePackageId: packageId,
      firmwareArtifactId: artifactId, simulationMode: false, status: 2, approvedAtUtc: null }] : [] })
    if (url.pathname === `/api/terminals/${phoneId}/firmware-jobs` && request.method() === 'POST') {
      expect(request.postDataJSON()).toEqual({ firmwarePackageId: packageId, firmwareArtifactId: artifactId, simulationMode: false })
      prepared = true; return route.fulfill({ status: 201, json: { id: 'fixture-job' } })
    }
    if (url.pathname === jobEndpoint && request.method() === 'GET') return route.fulfill({ json: {
      id: 'fixture-job', terminalId: phoneId, firmwarePackageId: packageId, firmwareArtifactId: artifactId,
      status: retryClaimed ? 3 : approved ? 4 : 2, simulationMode: false, liveExecutionConfigured: false, incomingCodeServerListening: true,
      safetyStateJson: retryClaimed ? JSON.stringify({ mode: 'incoming_code', attempt: 1, PacketsAttempted: 6, ExpectedPackets: 13,
        PacketsAcknowledged: 5, AcknowledgedBlocks: [0], approvedBlockCount: 3 }) : '{}',
      approvedAtUtc: approved ? '2026-01-01T00:00:00Z' : null, approvedByOperatorId: approved ? 'fixture' : '',
      codeTransitionId: approved ? 'fixture-transition' : null, codeScheduleId: approved ? 'fixture-schedule' : null,
      incomingAttemptLimit: approved ? 2 : 1, incomingAttemptCount: retryClaimed ? 2 : 0, incomingRetryEligible: false,
      cancelReason: '', createdAtUtc: '2026-01-01T00:00:00Z', steps: retryClaimed ? [
        { id: 'prior-transport', stepIndex: 101, name: 'live_code_transport', stepStatus: 3, succeeded: false, detail: 'Fixture incomplete result' },
        { id: 'current-claim', stepIndex: 110, name: 'live_code_claim', stepStatus: 2, succeeded: true, detail: 'Fixture claim' }
      ] : [], safetyChecks: [], rollBackPlan: null,
      hardwareValidationNotice: 'Fixture policy' } })
    if (url.pathname === `${jobEndpoint}/simulate`) {
      expect(request.method()).toBe('POST'); simulated = true
      return route.fulfill({ json: { status: 4 } })
    }
    if (url.pathname === `${jobEndpoint}/code-transitions`) return route.fulfill({ json: [
      { id: 'fixture-transition', codeScheduleId: 'fixture-schedule', sourceControllerRom: 'LABOLD',
        sourceControllerSoftware: 'A001', targetControllerRom: 'LABNEW', targetControllerSoftware: 'A002' }] })
    if (url.pathname === `${jobEndpoint}/approve`) {
      expect(request.method()).toBe('POST')
      expect(request.postDataJSON()).toMatchObject({ codeTransitionId: 'fixture-transition', maximumIncomingAttempts: 2, rollbackNotes: expect.any(String) })
      approved = true; return route.fulfill({ json: { approved: true } })
    }
    if (url.pathname.endsWith('/execute-live')) liveRequests++
    if (request.method() === 'GET') return route.fulfill({ json: [] })
    return route.fulfill({ status: 404 })
  })
  await signIn(page)
  await page.goto(`/firmware/packages/${packageId}`)
  await page.getByLabel('Primary artifact file').setInputFiles({ name: 'fixture.bin', mimeType: 'application/octet-stream', buffer: bytes })
  await page.getByRole('button', { name: 'Upload primary artifact' }).click()
  await expect(page.getByText('File present · Primary')).toBeVisible()
  expect(uploaded).toBe(true)
  await page.goto('/firmware/jobs')
  await expect(page.getByRole('checkbox', { name: /Prepare for live execution/ })).toHaveCount(0)
  await expect(page.getByText(/incoming code server is listening for approved scheduled callbacks/)).toBeVisible()
  await expect(page.getByLabel('Registered artifact')).toHaveValue(artifactId)
  await page.getByRole('button', { name: 'Prepare live update' }).click()
  await expect(page.getByRole('button', { name: 'Prepare live update' })).toBeVisible()
  expect(prepared).toBe(true)
  await page.goto('/firmware/jobs/fixture-job')
  await expect(page.getByRole('button', { name: /Run.*simulation/ })).toHaveCount(0)
  await page.getByLabel('Delivery configuration').selectOption('fixture-transition')
  await page.getByLabel('Maximum incoming attempts (including initial)').selectOption('2')
  await page.getByRole('button', { name: 'Approve live update' }).click()
  await expect(page.getByText(/Approval bound to terminal-initiated delivery/)).toContainText('fixture-schedule')
  await expect(page.getByText(/Waiting for the scheduled terminal callback/)).toBeVisible()
  await expect(page.getByText(/Attempts: 0\/2/)).toBeVisible()
  await expect(page.getByRole('button', { name: /Execute live/ })).toHaveCount(0)
  retryClaimed = true; await page.reload()
  const progress = page.getByRole('region', { name: 'Code delivery progress' })
  await expect(progress.getByText('Attempt 2 claimed.')).toBeVisible()
  await expect(progress.getByText('Current result pending')).toHaveCount(2)
  await expect(progress.getByRole('heading', { name: 'Previous attempt 1' })).toBeVisible()
  await expect(progress.getByText('6 of 13')).toBeVisible()
  await expect(progress.getByText('1 of 3')).toBeVisible()
  await expect(progress.getByText('Did not complete', { exact: true })).toHaveCount(0)
  expect(simulated).toBe(false); expect(approved).toBe(true); expect(liveRequests).toBe(0)
})

test('shows matched target update evidence on the exact NCC session without inventing an alarm', async ({ page, baseURL }) => {
  if (!baseURL) throw new Error('A local fixture origin is required.')
  const origin = new URL(baseURL).origin, token = 'fixture-version-observer', sessionId = 'fixture-target-report'
  let acknowledged = false
  const consoleErrors: string[] = []
  page.on('console', message => { if (message.type() === 'error') consoleErrors.push(message.text()) })
  await page.route('**/*', async route => {
    const request = route.request(), url = new URL(request.url())
    if (url.origin !== origin) return route.abort()
    if (!url.pathname.startsWith('/api/')) return route.continue()
    if (url.pathname === '/api/auth/login') return route.fulfill({ json: { token, role: 'Admin', displayName: 'Fixture admin' } })
    if (request.headers().authorization !== `Bearer ${token}`) return route.fulfill({ status: 401 })
    if (url.pathname === '/api/operator/dashboard') return route.fulfill({ json: { terminalsByStatus: [], activeCraftSessions: 0,
      openNccSessions: 0, failedDownloads: 0, uploadAlerts: { failed: 0, quarantined: 0 } } })
    if (url.pathname === '/api/cards/reconciliation-pending') return route.fulfill({ json: { paymentCount: 0, paymentTotal: 0, callCount: 0 } })
    if (url.pathname === '/api/field-events') return route.fulfill({ json: { total: 0, items: [] } })
    if (url.pathname === '/api/sip-modem') return route.fulfill({ json: { listening: false } })
    if (url.pathname === '/api/ncc/sessions') {
      expect(url.searchParams.get('sessionId')).toBe(sessionId)
      return route.fulfill({ json: [{ id: sessionId, terminalId: 'fixture-phone', status: 1, socketBound: false,
        correlationId: 'Fixture target NCC session', startedAtUtc: '2026-01-01T00:00:00Z', endedAtUtc: '2026-01-01T00:00:10Z', lastFrameSampleHex: null }] })
    }
    if (url.pathname === `/api/ncc/sessions/${sessionId}` && url.searchParams.get('clockOnly') === 'true')
      return route.fulfill({ json: { clockOffers: [] } })
    if (url.pathname === `/api/ncc/sessions/${sessionId}/firmware-update-observations`)
      return route.fulfill({ json: { observations: [{ jobId: 'fixture-update-job', partNumber: 'LABNEW', software: 'A002',
        observedAtUtc: '2026-01-01T00:00:04Z', targetConfigurationAcknowledged: acknowledged, firmwareUpdateVerified: acknowledged }] } })
    return route.fulfill({ status: 404 })
  })
  await signIn(page); await page.goto(`/ncc-sessions?sessionId=${sessionId}`)
  const evidence = page.getByRole('region', { name: 'Firmware update observations' })
  await expect(evidence.getByText('LABNEW A002')).toBeVisible()
  await expect(evidence.getByText(/configuration verification pending/)).toBeVisible()
  await expect(evidence.getByText(/Firmware update success/)).toHaveCount(0)
  acknowledged = true; await page.reload()
  await expect(evidence.getByText('Firmware update success (host verification)')).toBeVisible()
  await expect(evidence.getByText('Acknowledged', { exact: true })).toBeVisible()
  await expect(evidence.getByText(/not a terminal-originated alarm/)).toBeVisible()
  await expect(evidence.getByRole('link', { name: 'View update job' })).toHaveAttribute('href', '/firmware/jobs/fixture-update-job')
  expect(consoleErrors).toEqual([])
})
