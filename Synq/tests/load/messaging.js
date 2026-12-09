import http from 'k6/http'
import ws from 'k6/ws'
import { check, fail, sleep } from 'k6'
import { Counter, Rate, Trend } from 'k6/metrics'

const BASE_URL = __ENV.BASE_URL || 'http://localhost:8080'
const API = `${BASE_URL}/api/v1`
const WS_URL = `${BASE_URL.replace(/^http/, 'ws')}/api/v1/ws`
const VUS = Number(__ENV.VUS || 20)
const DURATION_S = Number(__ENV.DURATION_S || 120)
const SEND_EVERY_S = Number(__ENV.SEND_EVERY_S || 2)
const PASSWORD = __ENV.PASSWORD || 'Synq-load-1'
const RUN_ID = __ENV.RUN_ID || String(Date.now())
const DELIVERY_P95_MS = Number(__ENV.DELIVERY_P95_MS || 1000)
const SEND_P95_MS = Number(__ENV.SEND_P95_MS || 500)

const delivery = new Trend('message_delivery_ms', true)
const received = new Counter('messages_received')
const duplicates = new Counter('messages_duplicate')
const outOfOrder = new Counter('messages_out_of_order')
const sendOk = new Rate('message_send_ok')
const socketReady = new Rate('ws_session_ready')

export const options = {
  setupTimeout: `${Math.max(60, VUS * 5)}s`,
  scenarios: {
    chat: {
      executor: 'per-vu-iterations',
      vus: VUS,
      iterations: 1,
      maxDuration: `${DURATION_S + 60}s`,
    },
  },
  thresholds: {
    message_delivery_ms: [`p(95)<${DELIVERY_P95_MS}`],
    'http_req_duration{name:send}': [`p(95)<${SEND_P95_MS}`],
    message_send_ok: ['rate>0.99'],
    ws_session_ready: ['rate>0.99'],
    messages_duplicate: ['count==0'],
    messages_out_of_order: ['count==0'],
  },
}

function uuid() {
  return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, (c) => {
    const r = (Math.random() * 16) | 0
    return (c === 'x' ? r : (r & 0x3) | 0x8).toString(16)
  })
}

function request(method, path, session, body, name) {
  const params = {
    headers: { 'Content-Type': 'application/json', Origin: BASE_URL },
    tags: { name: name || path.replace(/[0-9a-f-]{36}/g, ':id') },
    jar: new http.CookieJar(),
  }
  if (session) params.headers.Cookie = `synq_session=${session}`
  return http.request(method, `${API}${path}`, body === undefined ? null : JSON.stringify(body), params)
}

function sessionOf(res) {
  const cookie = res.cookies.synq_session
  return cookie && cookie.length > 0 ? cookie[0].value : null
}

function signIn(email, displayName) {
  let res = request('POST', '/users', null, { email, displayName, password: PASSWORD }, 'register')
  if (res.status === 409) res = request('POST', '/sessions', null, { email, password: PASSWORD }, 'login')
  const session = sessionOf(res)
  if (res.status !== 201 || !session) fail(`sign in ${email}: HTTP ${res.status} ${res.body}`)
  const me = request('GET', '/users/me', session, undefined, 'me')
  if (me.status !== 200) fail(`me ${email}: HTTP ${me.status}`)
  return { session, userId: me.json('id') }
}

function joinWorkspace(owner, workspaceId, user, email) {
  const invitation = request('POST', `/workspaces/${workspaceId}/invitations`, owner.session, { email }, 'invite')
  if (invitation.status !== 201) fail(`invite ${email}: HTTP ${invitation.status} ${invitation.body}`)
  const token = String(invitation.json('link')).split('/').pop()
  for (let attempt = 0; attempt < 10; attempt++) {
    const res = request('POST', `/workspaces/${workspaceId}/members`, user.session, { invitationToken: token }, 'join')
    if (res.status === 201) return
    if (res.status !== 503) fail(`join ${email}: HTTP ${res.status} ${res.body}`)
    sleep(1)
  }
  fail(`join ${email}: still 503`)
}

export function setup() {
  const owner = signIn(`load-owner-${RUN_ID}@synq.test`, 'Load owner')
  const workspace = request('POST', '/workspaces', owner.session, { name: `Load ${RUN_ID}` }, 'workspace')
  if (workspace.status !== 201) fail(`workspace: HTTP ${workspace.status} ${workspace.body}`)
  const workspaceId = workspace.json('id')
  const channel = request(
    'POST',
    `/workspaces/${workspaceId}/channels`,
    owner.session,
    { name: 'load', visibility: 'PUBLIC' },
    'channel',
  )
  if (channel.status !== 201) fail(`channel: HTTP ${channel.status} ${channel.body}`)
  const channelId = channel.json('id')

  const users = []
  for (let i = 1; i <= VUS; i++) {
    const email = `load-${RUN_ID}-${i}@synq.test`
    const user = signIn(email, `Load user ${i}`)
    joinWorkspace(owner, workspaceId, user, email)
    const body = { userId: user.userId }
    const joined = request('POST', `/channels/${channelId}/participants`, user.session, body, 'participant')
    if (joined.status !== 200 && joined.status !== 201) fail(`participant ${email}: HTTP ${joined.status}`)
    users.push(user)
  }
  return { workspaceId, channelId, users }
}

function sendMessage(data, user) {
  const res = request(
    'POST',
    `/conversations/${data.channelId}/messages`,
    user.session,
    { clientRequestId: uuid(), text: `load ${Date.now()}` },
    'send',
  )
  const ok = res.status === 201 || res.status === 200
  sendOk.add(ok)
  check(res, { 'message accepted': () => ok })
}

export default function (data) {
  const user = data.users[(__VU - 1) % data.users.length]
  let lastSeq = 0
  const seen = {}

  const params = { headers: { Cookie: `synq_session=${user.session}`, Origin: BASE_URL } }

  const res = ws.connect(WS_URL, params, (socket) => {
    let ready = false

    socket.on('message', (raw) => {
      const frame = JSON.parse(raw)
      if (frame.type === 'session.ready') {
        ready = true
        socketReady.add(true)
        socket.send(JSON.stringify({ type: 'workspace.select', payload: { workspaceId: data.workspaceId } }))
        return
      }
      if (frame.type !== 'message.created' || frame.payload.conversationId !== data.channelId) return
      const message = frame.payload
      received.add(1)
      if (seen[message.seq]) {
        duplicates.add(1)
        return
      }
      seen[message.seq] = true
      if (message.seq < lastSeq) outOfOrder.add(1)
      lastSeq = Math.max(lastSeq, message.seq)
      const sentAt = Number(String(message.text).split(' ')[1])
      if (message.sender.userId !== user.userId && sentAt > 0) delivery.add(Date.now() - sentAt)
    })

    socket.setInterval(() => socket.send(JSON.stringify({ type: 'heartbeat', payload: {} })), 10_000)
    socket.setTimeout(() => {
      if (!ready) socketReady.add(false)
    }, 5_000)
    socket.setTimeout(() => {
      socket.setInterval(() => sendMessage(data, user), SEND_EVERY_S * 1000)
    }, 2_000 + Math.random() * SEND_EVERY_S * 1000)
    socket.setTimeout(() => socket.close(1000), DURATION_S * 1000)
  })

  check(res, { 'ws upgraded (101)': (r) => r && r.status === 101 })
}
