const { app } = require('@azure/functions')

const ACCESS_EVENTS_PATH = '/api/v1/access-events'
const FORWARDED_HEADERS = ['content-type', 'idempotency-key']
const UPSTREAM_TIMEOUT_MS = 30000

function problem(status, title) {
  return {
    status,
    headers: { 'Content-Type': 'application/problem+json' },
    jsonBody: { status, title },
  }
}

function upstreamHeaders(request, apiKey) {
  const headers = { 'X-Api-Key': apiKey }
  for (const name of FORWARDED_HEADERS) {
    const value = request.headers.get(name)
    if (value) headers[name] = value
  }
  return headers
}

app.http('accessEvents', {
  methods: ['POST'],
  authLevel: 'anonymous',
  route: 'v1/access-events',
  handler: async (request, context) => {
    const apiUrl = process.env.PARKIN_API_URL
    const apiKey = process.env.GATE_API_KEY
    if (!apiUrl || !apiKey) {
      context.error('PARKIN_API_URL and GATE_API_KEY app settings are required')
      return problem(500, 'Gate proxy is not configured')
    }

    try {
      const response = await fetch(new URL(ACCESS_EVENTS_PATH, apiUrl), {
        method: 'POST',
        headers: upstreamHeaders(request, apiKey),
        body: await request.text(),
        signal: AbortSignal.timeout(UPSTREAM_TIMEOUT_MS),
      })

      return {
        status: response.status,
        headers: {
          'Content-Type':
            response.headers.get('content-type') ?? 'application/json',
        },
        body: await response.text(),
      }
    } catch (error) {
      context.error('Forwarding to the Parkin API failed', error)
      return problem(502, 'Parkin API is unreachable')
    }
  },
})
