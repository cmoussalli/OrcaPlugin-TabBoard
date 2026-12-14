// `orca plugin check` renders the panel once per scenario, each with the worker on a fresh host.
import { defineCheck } from 'orca/testing'

export default defineCheck({
  fresh: { settings: { port: 48999, bindAddress: '127.0.0.1', discovery: false } }
})
