// The flows in run order. When a `required` flow stops on an error, the rest is skipped (they need its state).
import * as setup from './setup.mjs';
import * as home from './home.mjs';
import * as editor from './editor.mjs';
import * as datesEditor from './dates-editor.mjs';
import * as structuredEditor from './structured-editor.mjs';
import * as share from './share.mjs';
import * as vote from './vote.mjs';
import * as votePages from './vote-pages.mjs';
import * as structuredDates from './structured-dates.mjs';
import * as structuredDraft from './structured-draft.mjs';
import * as onlyIf from './only-if.mjs';
import * as results from './results.mjs';
import * as final from './final.mjs';
import * as viewerZone from './viewer-zone.mjs';
import * as edit from './edit.mjs';
import * as looks from './looks.mjs';
import * as theme from './theme.mjs';
import * as signin from './signin.mjs';
import * as admin from './admin.mjs';
import * as report from './report.mjs';
import * as mail from './mail.mjs';

// `when`: a flow that runs only in some setups (mail needs an SMTP server, scripts/npm-stack-test.sh).
export const flows = [setup, home, editor, datesEditor, structuredEditor, share, vote, votePages, structuredDates, structuredDraft, onlyIf, results, final, viewerZone, edit, looks, theme, signin, admin, report, mail];
