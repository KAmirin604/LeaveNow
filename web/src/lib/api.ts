const APP_HEADER = { 'X-LeaveNow': '1' }

type Problem = { title?: string; detail?: string; errors?: Record<string, string[]> }

export class ApiError extends Error {
  readonly status: number
  readonly fieldErrors: Record<string, string[]>

  constructor(status: number, message: string, fieldErrors: Record<string, string[]> = {}) {
    super(message)
    this.status = status
    this.fieldErrors = fieldErrors
  }
}

async function handle<T>(response: Response): Promise<T> {
  if (response.ok) {
    // 202 Accepted and 204 No Content come back without a body.
    const text = await response.text()
    return (text ? JSON.parse(text) : undefined) as T
  }
  let problem: Problem = {}
  try {
    problem = (await response.json()) as Problem
  } catch {
    // Body wasn't JSON; fall back to the status text.
  }
  throw new ApiError(
    response.status,
    problem.detail ?? problem.title ?? `${response.status} ${response.statusText}`,
    problem.errors,
  )
}

export const api = {
  get: <T>(url: string) => fetch(url).then((r) => handle<T>(r)),

  send: <T>(method: 'POST' | 'PUT' | 'DELETE', url: string, body?: unknown) =>
    fetch(url, {
      method,
      headers: body === undefined ? APP_HEADER : { ...APP_HEADER, 'Content-Type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
    }).then((r) => handle<T>(r)),

  upload: <T>(url: string, file: File) => {
    const form = new FormData()
    form.append('file', file)
    return fetch(url, { method: 'POST', headers: APP_HEADER, body: form }).then((r) => handle<T>(r))
  },
}
