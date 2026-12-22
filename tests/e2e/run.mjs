// MatBiz end to end against a running app: every flow (flows/*.mjs, in the order of their names) in both views (1360 px light, 390 px
// dark). A flow is a module whose default function gets { page, base, view, check, shot, noOverflow, look, account }; it may export
// `shots` for shots.mjs. After every flow the run checks that the console stayed free of errors and that no request was answered with
// 400 or more (a flow that expects such an answer asks with page.request, which is not watched). Before the flows of a view, every
// exported before({ page, base, account }) runs (the sign-in of flows/10-account.mjs). Ends with code 1 on any failure.
//
//   node tests/e2e/run.mjs http://localhost:2501
//
// Every module adds its own file (flows/40-stock.mjs); nobody changes this script for that.
import { account, check, eachView, launchOrExit, loadFlows, look, noOverflow, results, shot } from './lib.mjs';

const base = (process.argv[2] || 'http://localhost:2501').replace(/\/$/, '');
const flows = await loadFlows();
const browser = await launchOrExit();

try {
  await eachView(browser, async ({ view, page, watched }) => {
    console.log(`-- ${view.name}: ${view.width} px, ${view.colorScheme}`);

    // a flow may export before({ page, base, account }): from K-03 on the sign-in, so every flow works as a signed-in person
    for (const flow of flows.filter(f => typeof f.module.before === 'function')) {
      try {
        await flow.module.before({ page, base, account });
      } catch (e) {
        check(false, `${flow.name}: before ran (${e?.message || e})`);
      }
    }

    for (const flow of flows) {
      console.log(`   ${flow.name}`);
      watched.clear();
      if (typeof flow.module.default !== 'function') {
        check(false, `${flow.name} exports a default function`);
        continue;
      }

      try {
        await flow.module.default({
          page,
          base,
          view,
          account,
          check: (ok, text) => check(ok, `${flow.name}: ${text}`),
          shot: name => shot(page, `${view.name}-${name}`),
          noOverflow,
          look,
        });
      } catch (e) {
        check(false, `${flow.name} ran to its end (${e?.stack || e})`);
      }

      check(watched.errors.length === 0, `${flow.name}: no errors in the console${list(watched.errors)}`);
      check(watched.failed.length === 0, `${flow.name}: every request answered below 400${list(watched.failed)}`);
    }
  });
} finally {
  await browser.close();
}

console.log(results.failed === 0 ? `all ${results.passed} checks passed` : `${results.failed} of ${results.passed + results.failed} checks failed`);
process.exit(results.failed === 0 ? 0 : 1);

function list(items) {
  return items.length ? ` (${items.slice(0, 5).join(' | ')})` : '';
}
