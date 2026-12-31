// Generated from contracts/devflow/openapi.json by tools/generate-schema.mjs, with
// `npm run generate:api`. Do not edit: src/api/schema.test.ts fails when it is stale.

export interface paths {
    "/devflow/api/api-key": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * The caller's Anthropic API key
         * @description Whether one is set and when it was given. Never the key or any part of it. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        get: operations["getApiKey"];
        /**
         * Give Dev flow the caller's Anthropic API key
         * @description The key from the Claude Console, sealed in the vault and replacing any before it, given now. The space around it is dropped. Answers the status it leaves, never the key. 422 naming key for anything that does not look like an API key, sk-ant-api followed by more visible characters, a setup token among them, and nothing is stored; Dev flow does not ask Anthropic whether it works. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        put: operations["setApiKey"];
        post?: never;
        /**
         * Remove the caller's Anthropic API key
         * @description Forgets the key and its sealed secret. 204, whether or not there was one. 409, "These projects run on it: <names>", while any of the caller's projects runs on it, and nothing is removed. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        delete: operations["removeApiKey"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/attention": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * Whether something needs the caller, and how many, for the nav bar
         * @description Read from what Dev flow stored and never from GitHub. attention is true when count of GET /devflow/api/waiting is above 0, what waits for the caller there, or the caller's Claude login is due for renewal within a month or past it, and false otherwise. counts, left out when it holds nothing, gives a whole number from 1 by the path of the page it belongs to: /devflow, Needs you, that same count, and /devflow/running, Running now, busy_workers of GET /devflow/api/running; a page with none is left out, so a Claude login that is due alone is attention true without counts. The nav bar asks it with the session's cookie. Without a valid token, 401 with an empty body.
         */
        get: operations["getAttention"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/cards/{id}/answers": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Answer a card's questions, as the caller, and queue it
         * @description Sends the caller's answers to the questions of the reading reading_id of a card of Dev flow's own that needs answers: answers holds one for each question, in the reading's order, each either accept true, the reader's recommendation, or text, the caller's own, 1 to 4,000 characters once trimmed, never both. They are posted as one comment on the card's issue, as the caller's linked GitHub account and never as the app, listing each question with its answer and (recommended) where it was accepted; the comment's id is kept, so it never reads the card again, the answers are kept with the reading, and the card is queued, its build's brief carrying them under "Answers to its questions". A comment of the caller's on the issue that is exactly the one to post, left by a send whose answer was lost, is kept instead of posting it again. In order: 404 for a card the caller does not have; 422 without reading_id or answers; 409 when the card does not need answers; 409 when reading_id is not its newest reading; 422 when answers does not hold exactly one valid answer for each question; 409 when GitHub is not linked or the link has expired; then GitHub is asked. 204 once posted and kept. 409 when the card moved on while GitHub answered, the comment posted; 409 when GitHub refuses, with its reason; 503 when GitHub did not answer, nothing kept, and sending the same answers again finds a comment it took. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["answerCard"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/claude-login": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * The caller's Claude login
         * @description Whether one is set, when it was given and renew_by, a year after; state is none, ok, due_soon from 31 days before renew_by, or expired from renew_by on. Never the token or any part of it. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        get: operations["getClaudeLogin"];
        /**
         * Give Dev flow the caller's Claude login
         * @description The token from claude setup-token, sealed in the vault and replacing any before it, given now, so its year starts again. The space around it is dropped. Answers the status it leaves, never the token. 422 for anything that does not look like a setup token, sk-ant-oat followed by more visible characters, and nothing is stored; Dev flow does not ask Anthropic whether it works. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        put: operations["setClaudeLogin"];
        post?: never;
        /**
         * Remove the caller's Claude login
         * @description Forgets the login and its sealed token. 204, whether or not there was one. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        delete: operations["removeClaudeLogin"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/copy": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * The caller's copy of a feature
         * @description The caller's copy, the one not ended, or else the newest they asked for: its id, project_id, project, the repository's name, feature, its number, feature_title, commit, machine, the name of the machine chosen for it, null once that was removed, borrows, whether it takes the place of one of the project's workers, waits_for_place, whether it waits for that worker to finish its card and be gone, state, waiting, building, starting, up, failed or ended, address, where it opens once up, problem, why it failed, or why it ended when it was not closed, and asked_at, up_at, close_at, when it closes by itself, and ended_at, RFC 3339; commit_title, the first line of its commit's message, and commit_at, when that was committed, both null when GitHub did not answer them when it was asked for; and login, the made up account user and password its project's start creates, from the commit's .devflow/project.json, null for a project that names none; and latest_close_at, the latest it may close, eight hours after it was up, however much more time is given, null before. 204 when the caller never asked for one. Without a valid token, 401 with an empty body.
         */
        get: operations["getCopy"];
        put?: never;
        post?: never;
        /**
         * Close the caller's copy
         * @description Ends the caller's copy that has not ended, and gives its place back: a worker it borrowed from is wanted again as its project's placements say now. 204. 404 when they have none open. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        delete: operations["closeCopy"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/copy/more-time": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Keep the caller's copy open two more hours
         * @description Moves the end of the caller's copy that is up two hours later, never later than eight hours after it was up, its latest_close_at, and answers it as getCopy does, 200. 404 when they have none open; 409 with why, as detail, while it is not up yet, and when it already closes at the latest it may. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["giveCopyMoreTime"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/decisions/{id}/answer": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Answer the issue of a decision of a card Dev flow merged, as the caller
         * @description Answers a decision marked for the caller on a card of Dev flow's own that merged, by its id as listWaiting's decisions list it, exactly as the caller would by hand on GitHub: comment, trimmed and with nothing added, or "Looked at it: the decision stands." when it is left out or empty once trimmed, is posted on the decision's issue, and the issue is closed, both as the caller's linked GitHub account and never as the app, so GitHub stays the record; Dev flow keeps no answer of its own, and nothing is sent back: a fix is a new card. In order: 404 for a decision the caller does not have, or one whose issue is not opened yet; 422 when comment is longer than 10,000 characters once trimmed; 409 when its issue is closed, as Dev flow last read it or by an earlier answer; 409 when GitHub is not linked or the link has expired; then GitHub is asked. 204 once commented on and closed, the decision gone from Needs you at once, the project's read asked for and not waited for. 409 when GitHub refuses the comment or the close, with its reason, the comment posted in the second case; 503 when GitHub did not answer, after the project is read again. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["answerDecisionIssue"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/display": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * What needs the caller, for the front page
         * @description Read from what Dev flow stored and never from GitHub. needs: count, the count of GET /devflow/api/waiting, the number the menu says, and first, at most its first three items in the order Needs you draws them, each with kind, one of merge, waits, questions, decision, step, stopped, project_stopped, project_failing, budget, refused, setup, setup_stopped, setup_failed and merged_decision, a name and never words to show; title, as the code host or an agent gave it, or the repository's full name for an item of a whole project; project, the repository's name; feature, its feature's title, or null for an item of no feature or one whose feature the list does not name; and path, its page under Needs you, /devflow?item=<key>. projects, how many the caller has connected; stale, whether any project is stale or failing, as the waiting list says them; needs_relink, whether the caller's GitHub link has expired; and claude_login, where their Claude login stands, none, ok, due_soon or expired, as GET /devflow/api/claude-login says it. workers: each project of the caller's, in the order they were connected, with project, the repository's name, path, its board, next, how many of its cards come next, queued, reviewing or fixing with no run under way, and rows, one per wanted worker slot, the setup's, a trial's and a copy's left out, and one per worker slot lent to a copy, those free or on hold for the same reason as one, problems first, then working, on hold and free: state, working, free, on_hold or problem; count, how many workers the row is; reason, on hold all_paused, paused, schedule, budget, usage_limit, api_cap, no_claude_login, claude_login_expired, stopped, unwatched, cannot_run, setup, checking, rebuild, starting or trying, its place lent to the caller's copy of the feature in title until it closes, and with a problem not_heard or not_started, null otherwise; doing, working reading, building, checking, reviewing, fixing or joining_changes, null otherwise; title, working the card's or the feature's title, null for a check or a setup's run, free the title of the project's first card or feature that waits for the caller or null; feature, working on a card of a feature its title, null otherwise; since, working when the run started, not_heard when the worker was last heard from or null; until, when a hold ends by itself, or null; both RFC 3339 in the offset of the caller's time zone; and path, where it is acted on. recent: what happened since midnight at the start of yesterday in the caller's zone, newest first, at most five: kind, cards_merged, one per feature and day, or per project and day for cards on their own, feature_merged, feature_approved or card_stopped; count, how many cards were merged, 1 for every other kind; title, the feature's title, the card's for card_stopped, null for cards merged on their own; project, the repository's name; at, when, the newest merge of a cards_merged, RFC 3339 in the offset of the caller's zone; and path, the feature's page, the card's, or the project's board. A card is merged when it lands in its feature's branch or, on its own, in the default branch; the owner's own steps are none. week: the last seven days in the caller's zone, oldest first and today last, each with day, as 2026-12-27, and cards, how many were merged on it, 0 for a day with none. Names, titles, times and numbers, never words to show. The core calls it with the user's token in the Authorization header. Without a valid token, 401 with an empty body.
         */
        get: operations["getDisplay"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/github/link": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Start linking the caller's GitHub account
         * @description Stores a single use state and a PKCE verifier for ten minutes, and answers the code host's address to send the browser to, carrying the state and the S256 challenge. The code host sends the browser back to /devflow/github/callback. Without a valid token, 401 with an empty body; from another origin, 403.
         */
        post: operations["startGitHubLink"];
        /**
         * Unlink the caller's GitHub account
         * @description Removes the account, its two tokens and any link started. Nothing is revoked at the code host. Without a valid token, 401 with an empty body; from another origin, 403.
         */
        delete: operations["unlinkGitHub"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/github/repositories": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * The repositories the caller can connect
         * @description Every installation of the app the caller's GitHub account can reach, read as them, with the account it is on and its repositories, sorted by name, each saying whether it is already a project; and install_url, where to install the app. 409 when GitHub is not linked or the link has expired, 503 when GitHub did not answer. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        get: operations["listConnectableRepositories"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/health": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * Whether Dev flow serves
         * @description Needs no token. It answers whenever the process serves, and says nothing about what Dev flow depends on.
         */
        get: operations["health"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/machine/base-context": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * A machine fetches the base image's build context
         * @description The build context of the base image every worker runs on: devflow/worker.Dockerfile and every path it copies, at their paths in the repository, as a gzipped tarball packed into Dev flow's image at its release, so a machine that lacks the image builds it with docker build -f devflow/worker.Dockerfile -t <image> - and the tarball on standard input. Answered as application/gzip with X-Devflow-Base-Image, the image it builds, DEVFLOW_WORKER_IMAGE, the same base_image sync answers; ETag, the tarball's SHA-256 in lowercase hex in double quotes, which the program checks what it read against; and Cache-Control: no-store. 404 when Dev flow has no packed context, as in a test build and on the dev stack, which build the base image themselves. Takes the machine's key as Authorization: Bearer dfm_…, and nothing else: without a key a machine has now, 401 with an empty body. No Origin is needed, and no cookie is read or set.
         */
        get: operations["machineBaseContext"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/machine/copies/{id}/build-failed": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * A machine reports that a copy's image failed to build
         * @description output, the build's last lines, 1 to 100,000 characters. The copy of a feature, while it has not ended, ends failed, its problem saying its image did not build with the start and the end of them within 500 characters, and gives its place back. 204, also for a copy that had ended already, which keeps how it ended. 404 for a copy that is not on the machine, another machine's and another user's among them, the same as for none. 422 naming output when it is missing or breaks its rule. Takes the machine's key as Authorization: Bearer dfm_…, and nothing else: without a key a machine has now, 401 with an empty body. No Origin is needed, and no cookie is read or set.
         */
        post: operations["machineCopyBuildFailed"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/machine/copies/{id}/node-failed": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * A machine reports that the node beside a copy failed
         * @description reason, what the Tailscale node beside the copy of a feature came to, in words, with its last lines, 1 to 500 characters: it exited, Tailscale refusing the key among the reasons, or had no name within two minutes. The copy, while it has not ended, ends failed with it, and gives its place back. 204, also for a copy that had ended already, which keeps how it ended. 404 for a copy that is not on the machine, another machine's and another user's among them, the same as for none. 422 naming reason when it is missing or breaks its rule. Takes the machine's key as Authorization: Bearer dfm_…, and nothing else: without a key a machine has now, 401 with an empty body. No Origin is needed, and no cookie is read or set.
         */
        post: operations["machineCopyNodeFailed"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/machine/enroll": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * A machine trades a code for its key
         * @description The code "Add a machine" showed, and the machine's name, os, macos or linux, and arch, arm64 or x64. Marks the code used, records the machine as the code's user's, seen now, and answers its machine_id and its key, dfm_ and the base64url of 32 random bytes, with Cache-Control: no-store, the one time the key is sent: Dev flow keeps only its SHA-256. The one machine route without a key, no Origin needed, and no cookie read or set. 401 with an empty body for a code that is missing, not of the shape dfe_ and 22 base64url characters, not made, used already or made an hour ago or more, the same whatever the reason; 422 naming a field that breaks a rule, which spends no code.
         */
        post: operations["machineEnroll"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/machine/hello": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * A machine says what it is and runs
         * @description The machine's name, os, macos or linux, arch, arm64 or x64, program_version, the machine program's, docker, running or why Docker is not, docker_memory_bytes, Docker's MemTotal in bytes, more than zero, which may be left out or null, when Docker is not running, and update_problem, why the program could not update itself to Dev flow's release, 1 to 500 characters, not only spaces, which may be left out or null, when it did not fail. Records them, a hello without update_problem clearing the last, and marks the machine seen now, and answers release, Dev flow's release, DEVFLOW_RELEASE, which the program updates itself to when it is not its own. 422 naming a field that is missing or breaks a rule: every one but docker_memory_bytes and update_problem is required, and each other text is 1 to 255 characters, not only spaces. Takes the machine's key as Authorization: Bearer dfm_…, and nothing else: without a key a machine has now, 401 with an empty body. No Origin is needed, and no cookie is read or set.
         */
        post: operations["machineHello"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/machine/slots/{id}/key": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * A machine gets a new key for one of its slots
         * @description A new worker key for the slot, dfw_ and the base64url of 32 random bytes, answered this once as key with Cache-Control: no-store, which the machine program hands the worker it starts there through its environment. Dev flow keeps only its SHA-256. It replaces the slot's last key at once, so a worker holding that one is refused from its next request; another slot's key is untouched. The program asks for one each time it starts a worker; for a trial slot, the trial it is for begins building. 409 for a slot of the machine's that is not wanted, since no worker is to start in it; 404 for any other slot, another machine's or another user's among them, the same as for none. Takes the machine's key as Authorization: Bearer dfm_…, and nothing else: without a key a machine has now, 401 with an empty body. No Origin is needed, and no cookie is read or set.
         */
        post: operations["machineSlotKey"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/machine/slots/{id}/recipe": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * A machine fetches the recipe of one of its worker slots
         * @description What GET /devflow/api/worker/recipe answers a worker of the slot, read and recorded the same way: the file .devflow/Dockerfile of the slot's project, as text/plain with the commit it was read at in X-Devflow-Recipe-Version, X-Content-Type-Options: nosniff and Cache-Control: no-store; 404 when the repository has none; 422 naming the line when it copies files into the image; 503 when GitHub did not answer. With the machine's own key, so the machine program builds the image of a worker it replaces while the slot's old worker still holds a run, and no slot key is made or replaced. 404 for a slot that is not one of the machine's worker slots, its setup slot, which has no recipe, another machine's and another user's among them, the same as for none. Takes the machine's key as Authorization: Bearer dfm_…, and nothing else: without a key a machine has now, 401 with an empty body. No Origin is needed, and no cookie is read or set.
         */
        get: operations["machineSlotRecipe"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/machine/slots/{id}/tailscale": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * A machine gets the Tailscale key for the node beside a copy
         * @description For a wanted try slot of the machine's whose copy of a feature has not ended: key, the secret of the owner's Tailscale OAuth client with ?ephemeral=false&preauthorized=true added, so the node stays and needs no approval, and url, where the copy's project answers inside its container, which the node serves on 443; answered with Cache-Control: no-store, and handed by the machine program to the node through the docker process's environment alone. 409 with why, as detail, when the owner has given no key, saying where to give it. 404 for any other slot, one not wanted, of another kind, another machine's or another user's among them, the same as for none. Takes the machine's key as Authorization: Bearer dfm_…, and nothing else: without a key a machine has now, 401 with an empty body. No Origin is needed, and no cookie is read or set.
         */
        post: operations["machineSlotTailscale"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/machine/sync": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * A machine reports what it runs and is told its slots
         * @description listed, whether Docker listed the containers this time, false while it could not; containers, each container of its own the machine program runs: slot_id, the slot it was started for, state, Docker's, recipe_version, the recipe it was built from, null for a setup worker, and base_image; at most 256, and none when listed is false; and slots, how each slot stands on the machine as the program last reconciled it, at most 256, each slot_id, given once, state, starting, building, rebuilding, replacing, running, waiting or failed, and problem, 1 to 500 characters, not only spaces, or null, and address, for a try slot, the address of the Tailscale node beside its copy, https:// and a host ending in .ts.net with no port or path, which may be left out or null. Stores each reported slot's state and problem when it is one of the machine's, and an address as where its copy, not ended and with none yet, is opened, which its job waits for, a slot it says nothing of keeping what it had, and another machine's changing nothing. Marks the machine seen now, deletes every slot of the machine that is not wanted and for which no container is reported, but one lent to a copy of a feature, whose place it frees then, only when listed is true, and answers base_image, DEVFLOW_WORKER_IMAGE, and slots, every slot left on the machine, wanted or not, a copy's try slot among them, by project: id, project_id, project_name, the project's name as containers are named, kind, worker, setup, trial or try, number, wanted, memory_gb, the project's memory per worker, recipe_version, the project's recipe as last read for a worker slot, the commit of the trial it is for for a trial slot, the copy's commit for a try slot, null for a setup slot, trial, the trial a trial slot is for, the oldest of its project's not ended, null for any other slot and for a trial slot no trial wants, copy, the copy a try slot is for, not ended, null for any other, busy, whether a worker of the slot holds a run in progress, handed out and not ended or found lost, and retry, true once after the owner pressed "Try again" on the slot, which this sync clears, so the program tries again at once a build or a start that failed. Never another machine's slots. 422 naming a field that is missing or breaks a rule. Takes the machine's key as Authorization: Bearer dfm_…, and nothing else: without a key a machine has now, 401 with an empty body. No Origin is needed, and no cookie is read or set.
         */
        post: operations["machineSync"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/machine/trials/{id}/build-failed": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * A machine reports that a trial's image failed to build
         * @description output, the build's last lines, 1 to 100,000 characters. The trial, while it waits or builds, ends failed with them and no exit code, its last 200 lines kept, and its project's trial slot moves to its next trial or is no longer wanted. 204, also for a trial that had ended already, which keeps how it ended. 404 for a trial whose project has no trial slot on the machine, another machine's and another user's among them, the same as for none. 422 naming output when it is missing or breaks its rule. Takes the machine's key as Authorization: Bearer dfm_…, and nothing else: without a key a machine has now, 401 with an empty body. No Origin is needed, and no cookie is read or set.
         */
        post: operations["machineTrialBuildFailed"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/machines": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * The caller's machines
         * @description Every machine the caller enrolled, by when it did, with its name, os, arch, program_version and docker as it last said hello, both null before its first, docker_memory_bytes, Docker's memory as it last said, null before its first hello and while Docker was not running, memory_placed_gb, the sum over its wanted slots of each project's memory per worker, last_seen_at, when it enrolled or last said hello, online, whether that was less than 60 seconds ago, program_current, whether program_version is Dev flow's release, DEVFLOW_RELEASE, null before its first hello, and update_problem, why its program could not update itself to that release, as its last hello said, null when it did not say. Never its key, and never another user's machine. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        get: operations["listMachines"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/machines/enrollment": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * A code that enrols a machine
         * @description A new code, dfe_ and the base64url of 16 random bytes, answered this once with Cache-Control: no-store, with expires_at, an hour from now, and the two commands that install the machine program with it: command, at the public origin, for any machine, and local_command, at DEVFLOW_LOCAL_URL, for the machine the platform runs on, which cannot reach its own public address. Dev flow keeps only the code's SHA-256. It enrols one machine, once, within the hour; a newer code ends no older one. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["newMachineEnrollment"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/machines/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post?: never;
        /**
         * Remove a machine
         * @description Removes the machine and its key, so the key is refused from its next request. 204. 404 for a machine the caller does not have, another user's among them. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        delete: operations["removeMachine"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/machines/{id}/keep-free": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        /**
         * What a machine keeps free for other things
         * @description Takes {"keep_free_gb"}, a whole number of GB from 0 to 64, else 422 naming it, and answers it as saved: what the machine keeps free of Docker's memory for other containers than Dev flow's, which a copy of a feature never takes. 2 until set. 404 for a machine the caller does not have, another user's among them. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        put: operations["saveKeepFree"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/paused": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * Whether every project of the caller is paused
         * @description paused, whether the caller paused everything, and paused_at, when, null while not. Without a valid token, 401 with an empty body.
         */
        get: operations["getPaused"];
        /**
         * Pause every project of the caller, or continue them
         * @description paused true pauses every project of the caller, laid over each project's own pause: nothing new starts in any of them, as a project's pause holds it. false continues them, and a project paused on its own stays paused. Pausing what is paused, or continuing what runs, changes nothing, the time it was paused kept. 204; 422 when paused is missing. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        put: operations["pauseEverything"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * The caller's projects
         * @description Each connected repository, by owner and name, with last_read_at, when its last read that succeeded was, null before any; paused_at, when the caller paused it, null while it is not paused on its own, a pause of everything being in held; and its summary, computed from what Dev flow stored: cards, its cards counted by group, needs_you, the project's number in GET /devflow/api/waiting, every item of it that is the project's, as its board's Needs you says it, in_progress (reading, building, checking, reviewing and fixing), queued (queued and held) and done, an ignored card in none; workers, count, how many have said hello, and, of each slot's worker seen in the last day by its state, the one rule getDisplay and listWorkers read, online, how many are working, free or on hold, working, whether one is working, and problems, how many have a problem, not heard from for two minutes or not started by their slot; and held and cannot_run, the values listWorkers answers; setting_up, its setup steps done of total, six, while its state is setting_up, null once it is registered; and feature, its open feature, neither merged, closed nor ignored, with the most cards landed, the lowest number among equals, its number, title, landed, its cards in done, and total, its cards but an ignored one, null with none open. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        get: operations["listProjects"];
        put?: never;
        /**
         * Connect a repository, which makes it a project
         * @description Asks GitHub, as the caller, whether the repository is among those of the installation they can reach, and only then stores it, with the owner and name GitHub gave. 201 with the project. 404 for a repository the caller cannot reach through that installation, 409 when it is already a project or GitHub is not linked, 422 naming a missing field, 503 when GitHub did not answer. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["connectRepository"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post?: never;
        /**
         * Disconnect a project
         * @description 204, and everything Dev flow stored for it goes with it. Nothing changes on GitHub. 404 for a project the caller does not have. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        delete: operations["disconnectProject"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/board": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * The project's board
         * @description The project's board as its last read found it: columns, each column's key, backlog, queued, in_progress, needs_you and done in that order, and count, its cards across every lane, collapsed ones included, except needs_you's, which is the project's number in GET /devflow/api/waiting, every item of it that is the project's, its features' decisions and the owner's steps among them, so the board says what the menu and the list say; and lanes, started features first by when they started, then features not started, newest issue first, then finished features, merged, collapsed, until 14 days after they merged, but one with an owner step still open not collapsed and kept until it is closed, then the lane on their own, always last. A lane has its kind, feature or own, number, title and web_url, its parent's, null for own, whose title is "On their own", state, the feature's stored state, not_started for an unlabelled issue with sub-issues, null for own, progress, merged and total of a labelled feature's cards, null otherwise, collapsed, merged_on, the day a finished feature merged in the user's zone, as 2 Dec, null otherwise, actions, and cards: a feature's in sub-issue order, then its sub-issues that are no card; on their own in the order cards are handed out, high, none, low, each oldest first. A card has its number, title and web_url, card, whether Dev flow holds a card for it, false for an issue that is no card, column, its column's key, line, one sentence of where it is, tags, actions, what it offers, of start, back_to_backlog, hold, release, review, unreview, priority, merge, send_back and done, and merge, with head_commit, the commit merging it names, only while it waits for the owner's merge, null otherwise. Done holds cards and issues of the last 14 days. Read from what Dev flow stored, never from GitHub; every text from GitHub is to be shown as text. 404 for a project the caller does not have. Without a valid token, 401 with an empty body.
         */
        get: operations["getBoard"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/board/{number}/{action}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Act on a card or a lane of the board, as the caller
         * @description Writes action on GitHub as the caller's linked GitHub account and never as the app, on number, a lane's parent or a card: start puts the pick-up label on, back_to_backlog takes it off, hold and release put the hold label on and take it off, review and unreview the review label, priority, with priority high, normal or low, puts priority: high or priority: low on and takes the other off, normal both off, and done closes the issue as completed. In order: 404 for a project or issue the caller does not have on the board, or an action that is none of these; 422 when priority is missing or none of the three; 409 when the board, on what is stored now, does not offer the action for number; 409 when GitHub is not linked or the link has expired, and 503 when its renewal got no answer; then GitHub is asked. A label already on, or already off, is success. 204 once written, as soon as GitHub has: the project read that shows it is asked for and not waited for, so it may not be stored yet. 409 when GitHub refuses, with its status and words; 503 when GitHub did not answer, after the project is read again. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["actOnBoard"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/cards": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * The project's features and cards
         * @description The project's features as its last read found them, in the order their cards would be taken, priority and then the oldest: each with its number, title and web_url, its state, the reason it is there, null when there is nothing to say, its priority, changed_at, and its cards in their sub-issue order; and every card on its own, newest change first. A card has its number, title and web_url, its state, the reason it is there, null when there is nothing to say, what it waits for, its priority and changed_at. Read from what Dev flow stored, never from GitHub. 404 for a project the caller does not have. Without a valid token, 401 with an empty body.
         */
        get: operations["listCards"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/cards/{number}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * A card's whole story so far
         * @description The card as last read, its number, title, web_url, state and reason, and its pull_request, number and url, null before one was opened; each of its runs, newest first, with its kind, the worker it was handed to, when it started and finished, how long it took, its result and, for a failure, its reason and whether it lay in the card, the auth method, its tokens, input_tokens + cache_creation_input_tokens + output_tokens, and its cache reads beside them, each null when Claude gave none, the check's exit code, null only for a check on the card's own recipe whose trial never ran it, and the last lines of its output, failures, the lines of its whole output that show what failed, empty when none were recognised and null when it passed or for a check from before they were kept, own_recipe, whether a trial ran it on a worker built from the head's own .devflow/ because the card's change touches it, and trial, for such a check once its trial ended, its run_id, the trial's own run whose whole log readRunLog reads, null when no worker was handed its check, its state, passed, failed or lost, and has_log, null for a check the run's worker ran; the check null when it did not run, the commit it left, has_log, whether it has lines of its log, read through readRunLog, and log_pruned, whether it had a log that was deleted once kept its 90 days, both false for a run from before logs were kept; the latest report in its form, the latest build's, null when no build has handed one back; owner_decisions, the decisions for the owner of every report of its builds and fixes that succeeded, once each by what was chosen, in the order they first appeared, each as getFeature has a card's decisions, with its run_id, position, question, chosen, alternative, why, reviewer_view and answer; and each review, newest first, with the commit the worker reviewed, its verdict, summary, findings, each blocking or not with its file, line, what and why, the reviewer's view on each decision for the owner, when it was recorded, whether its copy is posted, and whether it is current, for the card's head commit; and the screenshots of its head commit, the commit, the pictures' names paired desktop and phone by page, read through getCardScreenshot, and the worker's note, null when its newest build that succeeded tried none. And the feature it is a card of, its number and title, null for a card on its own; and run_now, what the page says of running it outside its project's schedules: outside_schedule, whether its project is outside them now, something_to_run, whether it has something left to run, false for a card of a feature, whose feature is run now instead, and on, whether runCardNow's override of it holds. Read from what Dev flow stored, never from GitHub; every text from GitHub or an agent is to be shown as text. 404 for a project or a card the caller does not have. Without a valid token, 401 with an empty body.
         */
        get: operations["getCard"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/cards/{number}/drop": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Drop a card the caller stopped, taking its pick-up label off as them
         * @description Takes the project's pick-up label off the card's issue as the caller's linked GitHub account, never as the app, and leaves the card ignored, "Dropped by you", its branch, any pull request and its issue otherwise as they were. A read of the project keeps it so while the label is off; putting the label back picks it up again, as any card. In order: 404 for a project or card the caller does not have; 409 when the card is not stopped by the caller; 409 when it is a card of a feature, whose pick-up label is its feature's; 409 when GitHub is not linked or the link has expired; then GitHub is asked. 204 once the label is off, or GitHub says the issue does not carry it, and the card is dropped. 409 when GitHub refuses, with its reason; 503 when GitHub did not answer, with nothing changed in Dev flow. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["dropCard"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/cards/{number}/merge": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Merge a card's pull request that waits, as the caller
         * @description Merges a card of Dev flow's own, from Needs you, with a merge commit, as the caller's linked GitHub account and never as the app, only while Merge is offered for it and its pull request's head is head_commit, the commit everything that must pass held on, its CI among them, and the page showed. In order: 404 for a project or card the caller does not have; 422 without head_commit; 409 when the card is not waiting for the caller with a pull request; 409 when the project is stopped, since something landed on its default branch that Dev flow did not put there; 409 This card cannot be merged yet, its detail the card's reason, when Merge is not offered for it: its merge check is due, its recheck waits or runs, its conflict is being resolved, or something that must pass, CI among it, has not passed on its head; 409 when head_commit is not the commit that passed, after the project is read again; 409 when GitHub is not linked or the link has expired; then GitHub is asked. 204 once merged, as soon as GitHub has: the project read that makes the card done is asked for and not waited for, so it may not be stored yet. 409 when GitHub says the head moved, after the project is read again, and when GitHub will not merge it or refuses, with its reason; 503 when GitHub did not answer. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["mergeCard"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/cards/{number}/run-again": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Run a card the caller stopped again
         * @description Puts a card the caller stopped back where the run they stopped started from: a build's in queued, a review's in reviewing, a fix's in fixing in the same round, with the reason that state has. Nothing counts against it: its failures in a row and its fix rounds are as they were. In order: 404 for a project or card the caller does not have; 409 when the card is not stopped by the caller, one Dev flow stopped included, which their comment runs again. 204 once it is back. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["runCardAgain"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/cards/{number}/run-now": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Run a card on its own now, outside its project's schedules, as the caller
         * @description Every job of the card, its build, review, fixes and readings, is handed out whether or not its project is inside its schedules, and nothing else of the project is. It skips the project's schedules and nothing else: a pause, the project's or everything's, still holds it. It lasts until it has nothing left to run, every card of a feature and the feature itself waiting for the caller, done, stopped, refused, needing answers, held or ignored, when Dev flow ends it, so a card added or sent back later keeps to the schedules. Setting it again changes nothing. 204. In order: 404 for a project or a card the caller does not have; 409 when it is a card of a feature, which runs with its feature, so its feature is run now instead, and when it has nothing left to run. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["runCardNow"];
        /**
         * Take back running a card now, as the caller
         * @description The card keeps to its project's schedules again; once this answers, no job is handed out by the override it took back, and a run under way finishes. Taking back one not set changes nothing. 204; 404 for a project or a card the caller does not have. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        delete: operations["runCardBySchedule"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/cards/{number}/screenshots/{name}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * One of the pictures the worker took of a card's head commit, read from GitHub as the app
         * @description The PNG the card's newest build that succeeded listed as name, read from the branch pr-screenshots of the project's own repository, at devflow/<number>/<the head commit's first seven characters>/<name>.png, as the app. Always image/png, with X-Content-Type-Options: nosniff, Content-Security-Policy: default-src 'none' and Cache-Control: private, max-age=3600. 404 for a project or card the caller does not have, a card with no such build, or a name the build did not list, without asking GitHub; 404 when GitHub has no such file; 502 when what GitHub has is not a PNG or is over 5 MB; 503 when GitHub did not answer. Without a valid token, 401 with an empty body.
         */
        get: operations["getCardScreenshot"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/cards/{number}/send-back": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Send a card of Dev flow's own back, with a comment as the caller
         * @description Posts comment, trimmed and with nothing added, as the caller's linked GitHub account and never as the app: on the card's pull request for a card that waits for the caller, which the read of the project that follows takes, as any comment of his past the newest already taken, and starts a fix run with, which is not a review round; on the card's issue for a card that has stopped, which that read takes as a comment newer than the stop and runs the card again with; and on the card's issue for a card of a feature that has landed in the feature's branch, of a feature neither merged nor closed, which that read takes as a comment newer than the card's last run and sends the card back with, to be built again on a new branch. In order: 404 for a project or card the caller does not have; 422 when comment is missing, empty once trimmed, or longer than 10,000 characters; 409 when the card neither waits for the caller with its pull request, nor has stopped, nor has landed in an open feature; 409 when GitHub is not linked or the link has expired; then GitHub is asked. 204 once posted, as soon as GitHub has: the project read that takes it is asked for and not waited for, so it may not be stored yet. 409 when GitHub refuses, with its reason; 503 when GitHub did not answer. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["sendBackCard"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/features/{number}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * A feature's whole story so far
         * @description The feature as last read, its number, title, web_url, state and reason, null when there is nothing to say; its branch, the name and the commit it was at after the newest change its watch judged, or the one it was made at before any, null before the branch is made; its pull_request to the default branch, number and url, null before one is opened; and its cards in their sub-issue order, each with its number, title, web_url, state, reason, fix_rounds, the tokens of all its runs, input_tokens + cache_creation_input_tokens + output_tokens, and their cache reads beside them, the screenshots of its head commit as getCard has them, read through getCardScreenshot, and the decisions for the owner of every report of its builds and fixes that succeeded, once each by what was chosen, whatever its case and surrounding space, in the order they first appeared, each with the run_id of the newest run whose report made it, its position among that report's decisions, the question, what was chosen, the alternative and why in that report's words, the reviewer_view from the newest review of the commit that run left, null without one, and the answer that holds for it, fine, sent_back or merged, null before one, a fine to an earlier time the choice was made holding and a sent_back only up to the run it was given on, can_send_back, whether the card has landed in the feature's branch of a feature neither merged nor closed, so it can be sent back, and sent_back, its last send back, how many times, the pull request it had landed in and the owner's comments, null when it was never sent back; and pull_request, its pull request, number and url, the one it landed in once it is done, null before it has one; its own runs, each with has_log and log_pruned as getCard has them, with tokens and cache_reads, their sums by the same definition, and the reviews of the whole feature, newest first; fix_rounds, the rounds its reviews have started; and rounds, each fix of the whole feature newest first, as getCard has a card's rounds; and run_now, what the page says of running it outside its project's schedules: outside_schedule, whether its project is outside them now, something_to_run, whether it has something left to run, and on, whether runFeatureNow's override of it holds; and try, what the card "Try it" shows: offered, whether it has a branch with something on it and is neither merged nor closed; borrows, whether a copy asked for now would take the place of one of the project's workers, which finishes its card first and waits; first, whether no copy of the project has been up before; copy, the caller's newest copy of this feature as getCopy answers one, null when they never asked for one; waits_for, while that copy waits for the worker whose place it takes, the title of the card or feature that worker is busy with, null otherwise; run, that copy's run once handed out, its id, has_log and log_pruned, read through readRunLog, null before; log_tail, for a copy that failed, the last 20 lines of its run's log, oldest first, empty otherwise; and other, the caller's copy of another feature not ended, which asking for this one closes, its project_id, project, feature, feature_title and state, null when none. Read from what Dev flow stored, never from GitHub; every text from GitHub or an agent is to be shown as text. 404 for a project or a feature the caller does not have. Without a valid token, 401 with an empty body.
         */
        get: operations["getFeature"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/features/{number}/copy": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Ask for a copy of a feature, to try it
         * @description Asks for a copy of the feature at the commit its branch is at as Dev flow last recorded it, which never moves, and answers it as getCopy does, 200, keeping the commit's title and when it was committed, which GitHub not answering leaves out, and the login of its .devflow/project.json. A copy the caller has of the same feature at the same commit is answered as it is; any other they have, of any project, ends, so they have one at a time. Its place: among the caller's machines online, the one with the most room for the project's memory per worker, Docker's memory less every wanted slot's and less what it keeps free, also one with no worker of the project; else the place of one of the project's own workers, an idle one's before a busy one's, which finishes its card first and gets its place back when the copy ends; never another project's. A copy is not work: a pause, the schedules, the daily budget or a usage limit hold none. 404 for a project the caller does not have or a feature it does not have. 409 with why, as detail, while the caller has given no Tailscale key, saying where to give it, for a feature that cannot be tried, merged, closed, with no branch or nothing on it, for a commit whose .devflow/project.json is missing, not valid, or has no start or no url, and for no place anywhere, no machine online or too little memory on every one with no worker of the project to lend its place; nothing changes then. 503 when the code host did not answer. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["askForCopy"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/features/{number}/decisions/{run}/{position}/fine": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Answers a decision of a feature's card "Fine as it is", in Dev flow alone
         * @description Keeps the answer fine to the decision at position among the decisions of the report of run, a build or fix of a card of the feature, when that decision is marked for the owner and no newer report of the card makes the same choice again, so getFeature shows it at that run. Kept once, as first given: answering again, or answering a choice made again that an earlier answer holds for, changes nothing and answers the answer kept, with its answered_at. Never written to GitHub. 404 for a project, feature, run or decision the caller does not have, or one not marked for the owner; 409 when a newer report of the card made the same choice again, so the page is to be read again. Without a valid token, 401 with an empty body.
         */
        post: operations["answerDecisionFine"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/features/{number}/decisions/{run}/{position}/send-back": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Send a feature's card back from one of its decisions, with a comment as the caller
         * @description Posts a comment as the caller's linked GitHub account and never as the app, on the issue of the card whose report holds the decision at position of the report of run: the decision quoted, what was chosen and the alternative, then comment, trimmed. The read of the project that follows takes it as a comment newer than the card's last run and sends the card back with all of it, to be built again on a new branch, and the decision is kept answered sent_back. In order: 404 for a project, feature, run or decision the caller does not have, or one not marked for the owner; 422 when comment is missing, empty once trimmed, or longer than 10,000 characters; 409 when a newer report of the card made the same choice again; 409 when the decision is already answered, also by an answer fine to an earlier time the choice was made; 409 when its card has not landed in the feature's branch, or the feature is merged or closed; 409 when GitHub is not linked or the link has expired; then GitHub is asked. 204 once posted and the answer kept, as soon as GitHub has: the project read that takes it is asked for and not waited for. 409 when GitHub refuses, with its reason; 503 when GitHub did not answer, with no answer kept. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["sendBackDecision"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/features/{number}/merge": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * What merging a feature confirms, for the dialog that asks first
         * @description The feature's number and title, the default branch it merges into, its pull_request, number and url, the head_commit the merge names, review, approved when its newest review approved a commit that covers the head, changes when its newest review asked for changes, with its blocking findings as open_findings, and not_reviewed otherwise, and unanswered, how many decisions its cards marked for the caller have no answer, each of which merging confirms. Read from what Dev flow stored, never from GitHub; every text from GitHub or the reviewer is to be shown as text. In order: 404 for a project or feature the caller does not have; 409 as mergeFeature refuses, when it is not ready or waiting for the caller with its pull request, the project is stopped, or CI has not passed on its head. Without a valid token, 401 with an empty body.
         */
        get: operations["getFeatureMerge"];
        put?: never;
        /**
         * Merge a feature into the default branch, as the caller
         * @description Merges the feature's pull request into the default branch with a merge commit, as the caller's linked GitHub account and never as the app, only while its head is head_commit, the commit the page showed. In order: 404 for a project or feature the caller does not have; 422 without head_commit; 409 when the feature is not ready or waiting for the caller with its pull request; 409 when the project is stopped; 409 when CI has not passed on the feature's head, as the minute last read it; 409 when head_commit is not that head, after the project is read again; 409 when GitHub is not linked or the link has expired; then GitHub is asked. 204 once merged, as soon as GitHub has: the project read that makes the feature merged is asked for and not waited for, so it may not be stored yet. 409 when GitHub says the head moved, after the project is read again, and when GitHub will not merge it or refuses, with its reason; 503 when GitHub did not answer. The review's verdict is not among the refusals: the confirmation says it. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["mergeFeature"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/features/{number}/run-again": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Run a feature the caller stopped again
         * @description Clears the hold the caller's stop of one of the feature's own runs, a review, a fix or a conflict, put on it, so its next job is handed out, and it says what its state says. In order: 404 for a project or feature the caller does not have; 409 when the feature is not held by the caller's stop. 204 once it is released. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["runFeatureAgain"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/features/{number}/run-now": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Run a feature now, outside its project's schedules, as the caller
         * @description Every job of the feature, its cards' builds, reviews, fixes and readings, its conflicts, its review and its fix, is handed out whether or not its project is inside its schedules, and nothing else of the project is. It skips the project's schedules and nothing else: a pause, the project's or everything's, still holds it. It lasts until it has nothing left to run, every card of a feature and the feature itself waiting for the caller, done, stopped, refused, needing answers, held or ignored, when Dev flow ends it, so a card added or sent back later keeps to the schedules. Setting it again changes nothing. 204. In order: 404 for a project or a feature the caller does not have; 409 when it has nothing left to run. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["runFeatureNow"];
        /**
         * Take back running a feature now, as the caller
         * @description The feature keeps to its project's schedules again; once this answers, no job is handed out by the override it took back, and a run under way finishes. Taking back one not set changes nothing. 204; 404 for a project or a feature the caller does not have. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        delete: operations["runFeatureBySchedule"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/features/{number}/send-back": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Send a whole feature of Dev flow's own back, with a comment as the caller
         * @description Posts comment, trimmed and with nothing added, as the caller's linked GitHub account and never as the app, on the feature's pull request to the default branch, which the read of the project that follows takes, as any comment of his past the newest already taken, and starts a fix of the whole feature with, which is not one of its review's rounds. In order: 404 for a project or feature the caller does not have; 422 when comment is missing, empty once trimmed, or longer than 10,000 characters; 409 when the feature is neither ready nor waiting for the caller with its pull request; 409 when GitHub is not linked or the link has expired; then GitHub is asked. 204 once posted, as soon as GitHub has: the project read that takes it is asked for and not waited for, so it may not be stored yet. 409 when GitHub refuses, with its reason; 503 when GitHub did not answer. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["sendBackFeature"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/paused": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        /**
         * Pause a project, or continue it, as the caller
         * @description paused true pauses the project: no job of it is handed out, of any kind, a setup's and a check among them, until it is continued; a run under way finishes and its result is recorded as always, and reading GitHub goes on. false continues it. Pausing what is paused, or continuing what runs, changes nothing, the time it was paused kept. 204. In order: 422 when paused is missing; 404 for a project the caller does not have. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        put: operations["pauseProject"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/placements": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * Where a project's workers run
         * @description The machines the project's workers are placed on, by when each was placed and then by when it enrolled, each with machine_id, name, as the machine last said, online, whether it was seen less than 60 seconds ago, and workers, how many of the project's workers it should run, 0 to 8. A machine the project is not placed on is not listed. 404 for a project the caller does not have. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        get: operations["listPlacements"];
        /**
         * Place a project's workers on machines
         * @description Takes the whole list, [{"machine_id", "workers"}], and replaces the project's placements with it: a machine left out is no longer placed. Each machine_id is one of the caller's machines, given once, and each workers a whole number from 0 to 8; else 422 naming the entry's field, [<index>].machine_id or [<index>].workers, another user's machine refused as one that does not exist. Brings the project's worker slots up to date at once, which the machine program reads. Answers the placements as listPlacements does. 404 for a project the caller does not have. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        put: operations["savePlacements"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/refresh": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Read a project from GitHub now
         * @description 204 once it has been read, whether or not GitHub answered, which the list then says; 202 when the read is still under way after 10 seconds, and it goes on. 404 for a project the caller does not have. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["refreshProject"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/resume": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Resume a stopped project, accepting what landed on its default branch
         * @description Accepts commit, the commit the page showed the project stopped by, and records who resumed it, when, and that commit, so the project hands out work again. In order: 404 for a project the caller does not have; 422 when commit is missing or is not a full commit id; 409 when it is not stopped; 409 when it is stopped by another commit than commit, which landed since the page was shown. 204 once resumed. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["resumeProject"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/run-settings": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        /**
         * Change a project's models and budgets alone
         * @description Takes model_reading, model_building and model_reviewing, run_budget_usd, daily_token_budget and api_daily_usd, checked by saveProjectSettings's rules, and leaves every other setting as stored: the labels, what waits for the caller and its paths, the trusted accounts, runs_on, agents_change_ci, rerun_failed_ci, the other limits and worker_memory_gb. Each model is opus, sonnet or haiku; run_budget_usd a whole number of US dollars from 1 to 100; daily_token_budget null for off or a whole number of millions of tokens from 1 000 000 to 10 000 000 000; api_daily_usd null on subscription and on either of the other two a whole number of US dollars from 1 to 1000, by the project's stored runs_on, else 422 naming it. daily_token_budget and api_daily_usd are never left out, which is refused with 400 rather than read as off. Answers the settings as getProjectSettings does. Does not do the project's setup step settings. 422 naming each field that breaks a rule, 404 for a project the caller does not have. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        put: operations["saveRunSettings"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/runs/{run}/log": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * A run's log, a page at a time
         * @description The run's lines after the seq given as after, 0 when none is given, in seq order, at most 1,000 of them, each with its seq, at, kind and text, and more, whether the run holds lines after the last of these, to read with after set to its seq. Every text is shown as text, never as HTML. A run's lines are kept 90 days after it finished, so a run whose log was pruned, as one from before logs were kept, answers none; its story says which, with has_log and log_pruned. 404 for a project or run the caller does not have. Without a valid token, 401 with an empty body.
         */
        get: operations["readRunLog"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/runs/{run}/log/events": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * A run's log, as it happens
         * @description Server-sent events, text/event-stream: a start event at once, data null, then a line event for each of the last 200 lines the run stored, after the seq in Last-Event-ID when one is sent, then one for each new line as the worker's log route stores it, its data the line, seq, at, kind and text, and its id the seq; each text is shown as text, never as HTML. Once the run has ended, its last lines and then an end event, data null, and the stream closes; a run that has ended sends them at once. It ends without one when the token it was opened with runs out, or when it falls too far behind, and EventSource opens it again from its Last-Event-ID. 404 for a project or run the caller does not have. Without a valid token, 401 with an empty body.
         */
        get: operations["streamRunLog"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/runs/{run}/stop": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Stop a run under way, as the caller
         * @description Marks the run to stop. Its worker's next post to the run's log, at most 15 seconds later, is answered stop: it ends Claude Code, or the check or the project's start while one runs, SIGTERM to the process and everything it started and SIGKILL 10 seconds later; a build, a fix, a conflict, a feature's fix and a setup run commit what the working copy holds and push their branch when it has a commit beyond its base; and the result comes back with the outcome stopped. The run is recorded stopped_by_owner, never a failure: a card's build, review or fix leaves the card stopped, "Stopped by you"; a feature's review, fix or conflict holds the feature, "Stopped by you"; a reading, a setup run or a check is put back to run again. 202 once marked, and again for a run already marked, which changes nothing. In order: 404 for a project or run the caller does not have; 409 when the run has already ended. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["stopRun"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/schedules": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * When a project runs
         * @description runs_by, always or schedule; time_zone, the caller's, which every window is wall clock in; and schedules, its windows in their order, each with id, name, days, the days it starts on, mon to sun in the week's order, from and to, HH:MM, a to earlier than from ending the next day, and active, whether it is on; next_start, when a window that is on next starts, after the one it runs in ends, looked for over the next 8 days, null with none and for a project that runs always; and running_until, when it runs by schedule and is inside a window that is on, when that ends, windows that meet or overlap taken as one, null otherwise. Both are instants with the zone's own offset. 404 for a project the caller does not have. Without a valid token, 401 with an empty body.
         */
        get: operations["getSchedules"];
        /**
         * Replace when a project runs, as the caller
         * @description Takes runs_by and schedules, the whole list, and replaces both in one transaction, answering what it left as getSchedules does. A window without an id gets a new one, and one with an id keeps it. The rules: runs_by is always or schedule; schedules is a list, empty for none, of at most 20 windows; a name is 1 to 60 characters once trimmed, unique in the project whatever its case; days is a non-empty set of mon, tue, wed, thu, fri, sat and sun, kept once each in the week's order; from and to are HH:MM in 24 hours, different; active is true or false; an id is given at most once. In order: 404 for a project the caller does not have; 422 naming each field that breaks a rule, runs_by, schedules or schedules[i].<field>, and nothing is saved. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        put: operations["replaceSchedules"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/settings": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * A project's settings
         * @description The labels that pick and hold its cards, mark what needs the caller and mark a card for their review; whether a card's pull request waits for them, never, sometimes or always, with the three conditions of sometimes and the paths it watches; its trusted accounts, the GitHub logins whose cards, edits and comments count, the caller's linked login first and marked as theirs; the model that reads, builds and reviews its cards and the limits of its runs, run_budget_usd among them, the most a run may cost in whole US dollars; and questions, whether a card its reading found questions in waits for the caller's answers rather than going on the reader's recommendations; daily_token_budget, the tokens its runs may use in a day in the caller's time zone before it starts nothing new until midnight, null for off; runs_on, what its runs log in with, subscription, the default, subscription_then_api_key, the subscription and the caller's API key while their subscription is at its usage limit, or api_key, the caller's API key alone; api_daily_usd, its daily cap on the API key in whole US dollars, the cost of its runs on the key that finished today in the caller's time zone by Claude Code's estimate before it starts nothing new on the key, null on the subscription alone; worker_memory_gb, the memory each of its workers is given in whole gigabytes, 2 by default, which saveWorkerMemory changes; agents_change_ci, whether agents may push changes to its .github/workflows/, false by default and outside every preset; ci_grant, whether its installation has granted the app Workflows, which agents_change_ci needs, granted for workflows write, not_granted for read, nothing or an installation GitHub does not have, or unread when GitHub did not answer, read from GitHub as the app each time and kept there for five minutes, never stored; rerun_failed_ci, whether CI that failed on the head of a card's or a feature's pull request is run again once before it waits for the caller, true by default and outside every preset; actions_grant, whether its installation has granted the app Actions, which rerun_failed_ci needs, in the three words of ci_grant, granted for actions write, read as ci_grant is and never stored; and preset, the preset the settings match, fully_automatic, guided or only_i_merge, or custom, computed and never stored. 404 for a project the caller does not have. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        get: operations["getProjectSettings"];
        /**
         * Change a project's settings
         * @description Takes all twenty-six, never a preset, ci_grant or actions_grant, and answers them as saved with the preset they match and ci_grant and actions_grant as getProjectSettings reads them. A label is written, at most 50 characters, with no space at either end and no comma, and the four are different names whatever their case; waits_for_owner is never, sometimes or always, and sometimes has at least one of wait_when_marked, wait_when_paths and wait_when_decision; wait_paths is at most 100 glob patterns of at most 200 characters, none starting with ! or /, and a pattern given twice is kept once; trusted_logins is a list of GitHub logins that holds the caller's linked login, and a login given twice whatever its case is kept once; each model is opus, sonnet or haiku, and each limit within its range, run_budget_usd a whole number of US dollars from 1 to 100; questions is true or false; daily_token_budget is null for off or a whole number of millions of tokens from 1 000 000 to 10 000 000 000, and is never left out, which is refused with 400 rather than read as off; runs_on is subscription, subscription_then_api_key or api_key, and either of the last two only while the caller has given an API key, else 422 naming runs_on, "Give an API key on the Projects page first"; api_daily_usd is null on subscription and on either of the other two a whole number of US dollars from 1 to 1000, else 422 naming it; agents_change_ci is true or false, anything else 422 naming it, and is never left out, which is refused with 400 rather than read as off; check_minutes, the longest the project's check may take, is a whole number of minutes from 5 to 120, and is never left out, which is refused with 400; rerun_failed_ci is true or false, anything else 422 naming it, and is never left out, which is refused with 400 rather than read as either. worker_memory_gb is not among them: it is left as it is, whatever the body holds, and answered as stored. The first save also does the project's setup step settings, as accepting a setup run's proposal does. 422 naming each field that breaks a rule, 404 for a project the caller does not have. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        put: operations["saveProjectSettings"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/setup": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * A project's setup
         * @description state, setting_up until a check of any version of its .devflow/ has passed and its settings are accepted, then registered, and a project setting up starts no card's work, no reading or build; steps, in their order, each with whether it is done: setup, both files of .devflow/ on its default branch and valid, which a setup run writes when they are not, recipe, a version of .devflow/ read from its default branch, settings, the caller accepted the proposed settings or saved the settings once while the step waited, after the setup's pull request, without which it hands out no reading or build, values, each variable the project's newest setup run that succeeded listed and that can be given has a value, done when it listed none, worker, a worker built from that version said hello, and check, a check of that version passed; check, the newest check of that version, or of any before it is known, with its version, its commit, whether it passed, its exit code, the last 200 lines it printed, the names of its pictures of the project's address, why there are none, when, and whether another was asked for, or null before one ran; checking, whether a check of that version is running; check_worker, the name of the worker running it, or null when none runs; check_started_at, when its run began, or null when none runs; problem, why .devflow/ is not valid as last read, or null; setup, its newest setup run or null: its number, branch, state, queued, trying, checking, reviewing, fixing, waiting_for_owner, stopped or done, reason, pull request, whether a run of it is under way, the commit it waits at, its newest report in its form, with what it proposes, the values its tests need and what it could not settle, the review of that commit, and its newest trial or null, the one it waits for while trying: its state, wanted, building, checking, passed, failed or lost, the commit it tries, the worker that took its check, when its building began and when it ended, how many minutes it took, its check's exit code and its output, the check's last 200 lines, the build's or why it was lost, once it ended; proposal, the preset, why and the paths its newest setup run that succeeded proposed, which the settings step offers to accept, or null; can_send_back, whether the newest check failed and may be sent back; settings_waits, whether the settings step waits: not done, .devflow/ valid on the default branch and no sent back setup under way, the only time it is offered and a save does it; placed, whether the project is placed on a machine with at least one worker; and setup_machine, the name of the machine its setup slot is wanted on, whose machine program starts its setup worker, or null when no setup slot is wanted. 404 for a project the caller does not have. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        get: operations["getProjectSetup"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/setup/check-again": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Check a project's setup again
         * @description Asks for another check of the version whose newest check, the one getProjectSetup answers, failed: the next worker on that version that asks is handed it. 204. 409 when that check did not fail or another was already asked for; 404 for a project the caller does not have. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["checkProjectAgain"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/setup/checks/{check}/pictures/{name}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * One of a check's pictures of the project's address
         * @description The PNG its worker sent, as Dev flow stored it, checked when it came to be a PNG of at most 5 MB. Always image/png, with X-Content-Type-Options: nosniff, Content-Security-Policy: default-src 'none' and Cache-Control: private, max-age=3600. 404 for a project the caller does not have, or a check or name it does not hold. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        get: operations["getSetupPicture"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/setup/merge": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Merge a project's setup as yourself
         * @description Merges the pull request of the project's setup run as the caller, with their linked GitHub token, naming head_commit, the commit the page showed: only while it waits for them, its review approved, and its project is not stopped. A setup's pull request is never merged by Dev flow, whatever the project's settings. 204, and the setup is followed and the project read again. 404 for a project the caller does not have; 422 without head_commit; 409 when no setup waits, the project is stopped, the commit moved since it was shown, GitHub is not linked, or GitHub would not merge it; 503 when GitHub did not answer. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["mergeProjectSetup"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/setup/run-again": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Run a stopped setup again with a comment
         * @description Takes comment, trimmed, as the owner's comment on a setup run that stopped before it had a pull request, which has nothing on GitHub to comment on: the setup runs again with it, a fix of its branch, or a first run when nothing was pushed, with comment in its brief to be answered, as his comment on a setup's pull request runs one again. In order: 404 for a project the caller does not have; 422 when comment is missing, empty once trimmed, or longer than 10,000 characters; 409 when the project's newest setup has not stopped, has a pull request, which his comment on GitHub runs again, or is running, or the project no longer needs a setup. 204 once taken. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["runProjectSetupAgain"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/setup/send-back": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Send a failed check back with a comment
         * @description Takes comment, trimmed, as the owner's comment on the failed check of the project's newest version of .devflow/: a new setup run starts from the default branch on the next free devflow/setup-<k>, its brief holding the two files as they were at the commit checked, the check's output and comment, and its pull request is the setup's, reviewed, fixed and waiting for the caller. In order: 404 for a project the caller does not have; 422 when comment is missing, empty once trimmed, or longer than 4,000 characters; 409 when the newest check of the project's version did not fail, another check of it runs, or a setup is under way; 503 when GitHub did not answer for the files. 204 once taken. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["sendProjectSetupBack"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/slots/{slot}/retry": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Try again on a slot
         * @description Marks the slot, so its machine's next sync answers it as retry: true, once, and the machine program tries again at once a build or a start of its worker that failed, rather than at the recipe's next version or base image, or a minute later. Pressed again before that sync, it is still once. 204. 404 for a slot that is not the project's, or a project the caller does not have, the same for both. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["retrySlot"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/steps/{number}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * One of the caller's own steps, with what to do
         * @description One of the caller's own steps as the board and GET /devflow/api/waiting place it: a card in owner_step, an open issue carrying the owner step label, or such an issue closed, which is done. Its project_id, project_name and owner, its number, title and web_url, its feature, number and title, null for one on its own, waits, what it waits for in words, null when it can be done now and once it is done, done, whether its issue is closed, text, what its issue says, at most 20,000 characters, as of its last read, null for an issue that is no card, once it is done, and while not_trusted names someone, and not_trusted, the first of its author and its editors that is not a trusted account of the project now, null while all are. Read from what Dev flow stored, never from GitHub; text and title are to be shown as text. Marking it done is actOnBoard's done. 404 for a project the caller does not have, or an issue that is none of the caller's steps. Without a valid token, 401 with an empty body.
         */
        get: operations["getStep"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/stop-now": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Pause a project and stop every run of it under way, as the caller
         * @description Pauses the project, as pauseProject does, and then, in the same transaction, marks every run of it under way to stop, as stopRun marks one: each worker's next post to its run's log, at most 15 seconds later, is answered stop, it keeps what a pushing job did on its branch, and the run is recorded stopped_by_owner, its card "Stopped by you". Nothing of another project is stopped. stopped, how many runs were marked, a run marked before among them; 0 with none under way, and the project is paused all the same. 404 for a project the caller does not have. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        post: operations["stopProjectNow"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/values": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * A project's values step
         * @description values, each name the project's newest setup run that succeeded listed, in its order, then every other name the caller gave, by name: its name; why, what needs it as the setup said, or null for one it did not list; asked, whether it listed it; set_at, when the caller last gave it, or null while it has none; and problem, why a listed name cannot be given, or null. Never a value. done, whether every listed name that can be given has a value, true when none is listed. 404 for a project the caller does not have. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        get: operations["getProjectValues"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/values/{name}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        /**
         * Give one of a project's values
         * @description Seals value in the vault as the project's value named name, replacing any before it, for every job that runs the project's code, a build, a fix, a conflict, a feature's fix, a setup and a check, to carry into the environment of the agent, the check and the start; Dev flow scrubs it from everything it stores and posts. It is never answered again. In order: 404 for a project the caller does not have; 422 naming name when it is not capital letters, digits and underscores not beginning with a digit, is over 100 characters, begins with DEVFLOW_, CLAUDE_, ANTHROPIC_, GIT_ or PLAYWRIGHT_, or is PATH, HOME, LANG, USER, SHELL or TERM; 422 naming value when it is missing, holds a line break or a NUL, or is under 8 or over 4,096 characters, a shorter one being one scrubbing could not find without scrubbing ordinary words. 204 once sealed. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        put: operations["setProjectValue"];
        post?: never;
        /**
         * Remove one of a project's values
         * @description Removes the project's value named name; jobs handed out after carry it no more. 204. 404 for a project the caller does not have, or a name it has no value for. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        delete: operations["removeProjectValue"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/worker-memory": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        /**
         * Change a project's memory per worker
         * @description Takes worker_memory_gb, the memory each of the project's workers is given, its setup worker's too, a whole number of gigabytes from 1 to 16, else 422 naming it, and answers it as saved. A new project's is 2. getProjectSettings answers it, and saveProjectSettings never changes it. An agent token at everything may call it too, as the owner's devflow_change_settings does. Does not do the project's setup step settings. 404 for a project the caller does not have. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        put: operations["saveWorkerMemory"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/projects/{id}/workers": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * The project's workers
         * @description Every worker that has said hello with a key of one of the project's slots and whose slot is still there, by when it first did, with what it reported, when it was last seen, machine_name, the name of the machine its slot is on, slot_kind, worker, setup, trial or try, and slot_number, and rebuild: recipe when it runs another version of the recipe than Dev flow last read, base_image when it runs on another base image than the one released, or null; run, the run it holds under way, with kind, card_number, null for a feature's run, a check or a setup's, and feature_number, null for a card's run, a check or a setup's, or null when it holds none; doing, its state as Home says it, worked out in one place, for the last worker of its slot, with state, working, free, on_hold or problem, reason, doing, title, feature, since, until and waiting, the page of the item a free worker says waits for the caller, as GET /devflow/api/display's rows have them, or null for an older worker of the same slot; slots, every slot of the project, wanted or not, by machine in the Machines page's order, then kind and number, each with id, machine_name, kind, worker, setup, trial or try, number, wanted, and state and problem as its machine program last reported them in sync, state starting, building, rebuilding, replacing, running, waiting or failed and problem what is wrong, both null before the machine first reported the slot; recipe_version, the recipe's version as last read, null before then or when the default branch has none; and held, why the project hands out no work whichever worker asks, the first that applies: all_paused, when the caller paused everything, paused, when the caller paused the project, stopped, when something landed on its default branch that Dev flow did not put there, unwatched, when its default branch has not been read for five minutes, no_claude_login when its user has given no Claude login, claude_login_expired when it is past its renewal, both only for a project whose jobs carry the subscription, on it alone, or continuing on the API key while the caller's subscription is not at its usage limit, or null; cannot_run, once six runs in a row have failed outside their cards, "Dev flow cannot run <project>'s cards: <the last reason>", until a run succeeds, or null; and budget, once the project's runs that finished today in the caller's time zone used its daily budget, with used, budget, lifts_at, the next midnight there in its own offset, and sentence, "Daily budget reached, runs again at <day time>", the one rule's own, which holds it after a pause and before every other hold in held, or null; and on_the_key, while the project's jobs carry the API key, on it alone or continuing on it while the caller's subscription is at its usage limit, with until, the subscription's reset in the caller's time zone's own offset, null on the key alone, spent, what its runs on the key that finished today cost in US dollars by Claude Code's estimate, cap, its daily cap, sentence, "Running on the API key until <day time>" or "Running on the API key", and spend, "<spent> of <cap> USD today", or null. No key is ever in it. 404 for a project the caller does not have. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        get: operations["listWorkers"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/running": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * The caller's runs under way
         * @description Every run under way of the caller's projects, oldest first, as Running now shows each: its project, its worker by the name it said hello with, its kind, state, running or checking once its check runs, stopping when the caller marked it to stop and its worker has not ended it yet, its card's or its feature's number and title, null for a setup's run or a check, a fix's round, the model its job was handed out with, null for a check, when it started, its tokens so far, input_tokens + cache_creation_input_tokens + output_tokens, and its cache reads so far beside them; busy_workers, how many workers hold them; and next, the cards that come next, Next up: every card of the caller's projects queued, waiting to be read, or waiting for its review or its fix round, with no run under way, in each project's queue order and across projects by priority label and then age, at most 50, each with its project, number, title, state, the job due for it, the sentence of the reason the one rule gives it, null for one that runs as soon as a worker asks, and where that reason is acted on, link, card with link_card, waiting_for_you, project_page, settings, schedules, the card "When it runs" on its project's settings page, or budget, the card "Usage" there, where its daily budget is raised, null where it has no place, feature, the number of the feature it is a card of, null for a card on its own, and run_now, whether the one rule holds it only for its project's schedules, so runFeatureNow on its feature, or runCardNow on a card on its own, would run it; and next_more, how many come after those 50; and copy, the caller's copy of a feature not ended, a row of its own and counted in no busy worker, with project_id, project, the repository's name, feature, its number, feature_title, state, waiting, building, starting or up, and address, where it opens once up, null before; null when they have none. Without a valid token, 401 with an empty body.
         */
        get: operations["listRunning"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/running/events": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * The caller's runs under way, as they change
         * @description Server-sent events, text/event-stream: a running event at once, its data what GET /devflow/api/running answers, and another whenever that changed, a run started or ended, its state or its tokens moved, or a card next came, went or changed its reason, read again every 2 seconds; nothing while nothing changes. It ends when the token it was opened with runs out, and EventSource opens it again. Without a valid token, 401 with an empty body.
         */
        get: operations["streamRunning"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/status": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * Which code host Dev flow talks to, and the caller's GitHub link
         * @description code_host is fake when GitHub is faked, which every Dev flow page then says in a banner, and github otherwise. github.state is none, linked or needs_relink, with the login it was linked as, null with none. Without a valid token, 401 with an empty body.
         */
        get: operations["status"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/tailscale-key": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * The caller's Tailscale key, for trying features
         * @description Whether one is set and when it was given. Never the key or any part of it. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        get: operations["getTailscaleKey"];
        /**
         * Give Dev flow the caller's Tailscale key, for trying features
         * @description The secret of an OAuth client made in Tailscale whose tag is tag:try, sealed in the vault and replacing any before it, given now. The space around it is dropped. Answers the status it leaves, never the key. 422 naming key for anything that is not tskey-client- followed by letters, digits and dashes, an auth key among them, and nothing is stored; Dev flow does not ask Tailscale whether it works, and a copy it is refused for fails saying so. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        put: operations["setTailscaleKey"];
        post?: never;
        /**
         * Remove the caller's Tailscale key
         * @description Forgets the key and its sealed secret, so no new copy can be asked for until another is given. A node that joined already stays in the caller's network. 204, whether or not there was one. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        delete: operations["removeTailscaleKey"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/time-zone": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * The caller's time zone
         * @description time_zone, the IANA id every schedule of the caller's and every day Dev flow counts for them is read in; Europe/Stockholm until they set another. Without a valid token, 401 with an empty body.
         */
        get: operations["getTimeZone"];
        /**
         * Set the caller's time zone
         * @description Takes time_zone, an IANA id: UTC, or an area and a place joined by /, of letters, digits, _, + and -, at most 64 characters, that .NET's own zones know, such as Europe/Stockholm; a Windows id such as W. Europe Standard Time is refused. Used by every project of the caller's, its schedules and its days, at once. 200 with the zone as saved; 422 naming time_zone for anything else. Without a valid token, 401 with an empty body; a change from another origin, 403.
         */
        put: operations["setTimeZone"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/usage": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * What the caller's projects, features and cards used
         * @description Counts the runs started in period, 7d or 30d, rolling, so many times 24 hours back from now, or all, 30d without one. period, as counted, and projects, each of the caller's projects with a run in it, most tokens first: its id and name; runs, agent_ms, the sum of the runs' times, each as its worker measured it, or from its start to its end, or to now while it runs; tokens, input_tokens + cache_creation_input_tokens + output_tokens; and cache_reads beside them, never in them; setting_up, the same for its checks and its setup's runs, null with none; features, each with a run in the period of its own or of one of its cards, most tokens first, with its number, title, the same figures over its own runs and its cards', elapsed_ms, from the first start of any of them to the last end, or now while one runs, fix_rounds, the rounds of the whole feature its reviews started, sent_back, how many times its cards were sent back, own, the same figures for its own runs alone, its readings, reviews, fixes and conflicts, null with none, and cards, its cards with a run in the period; cards, its cards on their own with a run in the period; and days, its tokens per day, the last 30 days ending today in Dev flow's time zone, Europe/Stockholm, oldest first, whatever the period, each its date, the tokens of the project's runs started on it, 0 with none, and api_key_usd, what the project's runs on the API key that finished on it cost in US dollars by Claude Code's estimate, as its daily cap counts them, null when none did. A card, most tokens first, has its number, title, null for one Dev flow no longer holds, the same figures, elapsed_ms over all its runs, fix_rounds, the rounds its reviews started, and sent_back, how many times it was sent back; elapsed, fix rounds and sends back are the card's or the feature's whole, not the period's. Read from what Dev flow stored, never from GitHub. 422 naming period for any other. Without a valid token, 401 with an empty body.
         */
        get: operations["getUsage"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/waiting": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * What waits for the caller, as last read
         * @description Read from what Dev flow stored and never from GitHub. own_items are Dev flow's own, read from its own tables, each named by its kind: project_stopped, a project stopped because something landed on its default branch that Dev flow did not put there, with the commit, who did it, when, and the commit's address on GitHub; and budget_reached, a project whose runs that finished today in the caller's time zone used its daily budget, with used, the tokens by the one definition, budget, lifts_at, the next midnight there in its own offset, and time_zone, worked out as the list is read and gone once the budget is raised or the day ends; the stopped projects first, then the budgets, each by project; cards are Dev flow's own cards whose pull requests wait for the caller, and not while Dev flow still works on them, their merge check due, a recheck to come or running, or a conflict an agent's, each with its pull request, the head commit merging names, the one everything that must pass, CI among it, held on, or otherwise the one its run built and checked, the branch it merges into, the report's summary, the decisions the agent marked for the caller with the count of the others, the check Dev flow ran, review, the reviewer's verdict on its head commit with its summary and how many findings block, null when it has none, can_merge, whether Merge is offered, false while something that must pass, CI among it, has not on its head and while the project is stopped, and ci_passed, whether everything that must pass did, so only the project's stop can hide Merge, by project and number; stopped_cards are Dev flow's own cards that stopped, each with its issue's address, where a comment runs it again, why it stopped, when, its pull request's address or null, stopped_by_owner, true for a card the caller stopped, which Run again and Drop act on in place of a comment, and feature_number, its feature's number or null for a card on its own, by project and number; stopped_features are Dev flow's own features held because the caller stopped one of their own runs, a review, a fix or a conflict, each with its parent's address, the state it is held in, its reason and when it was stopped, which Run again releases, by project and number; refused_cards are Dev flow's own cards refused as too thin to build, each with its issue's address, where an edit or a comment reads it again, what is missing, each a line, and when it was refused, by project and number; question_cards are Dev flow's own cards whose reading found questions, with the project's questions on, that wait for the caller's answers, each with its id, which the answers route names, its issue's address, its feature, number and title, or null for a card on its own, reading_id, the reading that asked them, each question with the reader's recommendation and why, in order, and when it was read, by project and number; failing_projects are the projects whose runs have failed outside their cards six times in a row, each with message, "Dev flow cannot run <project>'s cards: <the last reason>", the reason, how many failures, since when and until when it hands out no job, shown until a run succeeds, by project; decisions are the open issues Dev flow opened for the decisions the agent marked for the caller on cards it merged, each with what was chosen, the alternative, why and the reviewer's view, by project, oldest first, until the caller closes it on GitHub; setup_projects are the projects whose newest check of their setup failed with no other asked for since, so that version's workers get nothing, each with its state, setting_up or registered, the version, the check's exit code and when it failed, by project, its output and Check again being on the project's page; count is the own items, the cards, the stopped and refused cards, the stopped features, the failing projects, the decisions, the features, the question cards and the setup projects, plus one when needs_relink; projects says for each when it was last read, stale when that is more than five minutes ago or never, and failing when its last read failed. Without a valid token, 401 with an empty body.
         */
        get: operations["listWaiting"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/whoami": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * The account the request's token names
         * @description From the token alone. Without a valid token, 401 with an empty body.
         */
        get: operations["whoami"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/worker/hello": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * A worker introduces itself
         * @description The worker's id, a UUID it made when it started, its name, the container's hostname, and the recipe version and base image it runs. Records the worker in the key's project, or brings it up to date, and marks it seen. 204. 422 naming a field that is missing or breaks a rule: every one is required, and each text is at most 255 characters. Takes the worker's key, its slot's, as Authorization: Bearer dfw_…, and nothing else: without a key a slot has now, 401 with an empty body. No Origin is needed, and no cookie is read or set.
         */
        post: operations["workerHello"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/worker/jobs/next": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * A worker asks for work
         * @description Marks the worker seen and answers its next job, 200 with Cache-Control: no-store: the first of its project's queued cards that waits for nothing, by priority, high, none, low, then oldest first, moved to building, with a run recorded for this worker. The job holds the card, the repository, the branch, the brief, the report's schema, the check, credential, what the agent logs in with, kind subscription with the run's user's Claude token or kind api_key with their API key, as the project runs on, a project continuing on the key carrying the key while its user's subscription is at its usage limit and the subscription from the first job after it resets, a push key narrowed to the repository and its expiry, the committer and the limits; and values, the project's values by name, for the environment of the agent, the check and the start, on every job that runs the project's code, a build, a fix, a conflict, a feature's fix, a setup and a check, and empty on a reading and a review. 204 when there is no work for it: a project that is stopped, or whose default branch has not been watched for five minutes, no card to take, a project whose job would carry the subscription and whose user has no Claude login or one past its renewal, one on the subscription alone while its user's subscription is at its usage limit, a project whose job would carry the API key and whose user has given none, a worker that needs a rebuild, running another version of the recipe than Dev flow last read or another base image than the one released, a worker whose slot is not wanted, while a run it holds still finishes, or the code host not answering what a job needs, such as the project's .devflow/project.json. 409 for a worker that has not said hello in the key's project, which says hello and asks again; 422 without worker_id. Takes the worker's key, its slot's, as Authorization: Bearer dfw_…, and nothing else: without a key a slot has now, 401 with an empty body. No Origin is needed, and no cookie is read or set.
         */
        post: operations["workerNextJob"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/worker/jobs/{id}/log": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * A running job's log, and its heartbeat
         * @description What the worker sends from the job's start until its result is sent: every 2 seconds when it has new lines, every 15 with none. lines, at most 500, each with seq, its place in the run's log from 1, a positive whole number; at, a time; kind, one of text, tool, tool_result, check, system; and text, 1 to 4000 characters, a longer one cut to 4000 ending in "… (cut)". Each text has every value of the project scrubbed from it before it is stored. A line whose seq the run already holds is skipped, so a retried post never doubles one, and gaps are allowed. A run keeps at most 20,000 lines; past that one system line, "The rest of this run's log was not kept", and nothing more. usage, optional, the run's token figures so far, input_tokens, cache_creation_input_tokens, cache_read_input_tokens and output_tokens, each a whole number, 0 or more; it sets the run's figures, which its result's usage replaces. Every post, with lines or none, is the run's heartbeat and marks the worker seen: a run whose worker has sent nothing for 2 minutes is lost. 200 with stop, whether the owner marked the run to stop, so the worker ends it now. Only for the worker holding the job, named by worker_id, while it runs; 404 for any other worker, a job that is not one of the project's, or one that has finished. 422 naming a field that is missing or breaks a rule. Takes the worker's key, its slot's, as Authorization: Bearer dfw_…, and nothing else: without a key a slot has now, 401 with an empty body. No Origin is needed, and no cookie is read or set.
         */
        post: operations["workerJobLog"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/worker/jobs/{id}/progress": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * A running job moves on
         * @description With state checking, the agent has finished and the check runs: the card moves from building to checking. 204. Only for the worker holding the job, named by worker_id, while it runs; 404 for any other worker, a job that is not one of the project's, or one that has finished. 422 without worker_id, or with a state that is not checking. Takes the worker's key, its slot's, as Authorization: Bearer dfw_…, and nothing else: without a key a slot has now, 401 with an empty body. No Origin is needed, and no cookie is read or set.
         */
        post: operations["workerJobProgress"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/worker/jobs/{id}/push-key": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * A fresh push key for a running job
         * @description A new push key for the job's repository, narrowed to fetching and pushing code, with when it expires, 200 with Cache-Control: no-store, since a key lasts an hour and a run up to 90 minutes. Only for the worker holding the job, named by worker_id, while the job runs; 404 for any other worker, a job that is not one of the project's, or one that has finished. 503 when the code host made no key now, which the worker asks for again; 422 without worker_id. Takes the worker's key, its slot's, as Authorization: Bearer dfw_…, and nothing else: without a key a slot has now, 401 with an empty body. No Origin is needed, and no cookie is read or set.
         */
        post: operations["workerPushKey"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/worker/jobs/{id}/result": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * A job has ended
         * @description What the worker sends when its job ends, whatever happened: outcome, succeeded with the agent's report, failed with the failure's reason and whether it lies in the card, or stopped, when the owner stopped the run, with report, failure, check and pictures null and the commit a pushing job pushed of what it did, or none; the check's exit code and the last 200 lines of its output, null when it did not run; the branch, which must be the job's, and its head commit; the auth method; Claude's usage as it came, an object; the duration in milliseconds; the last 200 lines of stderr; and permission_denials, the actions the agent was refused, an array or null. Each is stored on the run as it came. A build's report is read against contracts/devflow/report.schema.json, and one that does not match is a failure in the card; a review's report is its verdict, read against contracts/devflow/verdict.schema.json, and one that does not match is a failure in the run, never a verdict. A review's head_commit is the commit it was handed, or null on a failure; any other is 422. A run stopped is stopped_by_owner, never a failure: a card's build, review or fix leaves the card stopped, "Stopped by you", counting nothing; a feature's own run holds the feature; a reading, a setup or a check is put back. A failure outside the card puts the card back in queued, counting nothing against it; a failure in the card, a report that does not match, a report that stopped, a check that did not run or failed stop it with why; otherwise the card waits, checked, for its pull request. A check runs no agent: its report is null, a success means the check ran and carries its result, which is the verdict on the version, and pictures, its address taken at both sizes as PNGs of at most 5 MB, base64, named as screenshots names them; pictures on any other job are 422. A setup's success is validated by Dev flow at the commit it names, its .devflow/Dockerfile by the recipe route's rules and its .devflow/project.json by its schema, as its check; 503 when GitHub did not answer, and the worker sends the result again. A card's build, fix or recheck whose head changes .devflow/ against its base, read from GitHub first, is checked on its own recipe: its own check is set aside, a trial of the head runs the card's check and its result is judged as the worker's would have been; 503 when GitHub did not answer, and the worker sends the result again. 204. Only for the worker holding the job while it runs, and once; 404 otherwise. 422 naming a field that is missing or breaks a rule. Takes the worker's key, its slot's, as Authorization: Bearer dfw_…, and nothing else: without a key a slot has now, 401 with an empty body. No Origin is needed, and no cookie is read or set.
         */
        post: operations["workerJobResult"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/devflow/api/worker/recipe": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /**
         * The project's recipe, to build a worker from
         * @description The file .devflow/Dockerfile of the key's project, from its repository's default branch, read as the app at the newest commit that changed anything under .devflow/, the project's setup version, which is recorded as the project's recipe_version; or, with commit, a full commit id of 40 or 64 lowercase hex digits, read as the app at that commit, which a trial's worker is built from, recording nothing: text/plain, with that commit's id in X-Devflow-Recipe-Version, X-Content-Type-Options: nosniff and Cache-Control: no-store. 404 when the repository has none, or has no such commit or no recipe at it; 422 naming commit when it is not a full commit id, and naming the line when it copies files into the image, a COPY or an ADD in any case, after continued lines are joined, or when it is not UTF-8 text of at most 64 KB; 503 when GitHub did not answer. Takes the project's worker key as Authorization: Bearer dfw_…, and nothing else: without a key the project has now, 401 with an empty body.
         */
        get: operations["workerRecipe"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
}
export type webhooks = Record<string, never>;
export interface components {
    schemas: {
        AllPausedState: {
            paused: boolean;
            /** Format: date-time */
            paused_at: null | string;
        };
        AnswersRequest: {
            answers: null | components["schemas"]["GivenAnswer"][];
            /** Format: uuid */
            reading_id: null | string;
        };
        ApiKeyRequest: {
            key: null | string;
        };
        ApiKeyStatus: {
            /** Format: date-time */
            given_at: null | string;
            set: boolean;
        };
        Attention: {
            attention: boolean;
            counts?: null | {
                [key: string]: number;
            };
        };
        Board: {
            columns: components["schemas"]["BoardColumn"][];
            lanes: components["schemas"]["BoardLane"][];
        };
        BoardActionRequest: {
            priority: null | string;
        };
        BoardCard: {
            actions: string[];
            card: boolean;
            column: string;
            line: string;
            merge: null | components["schemas"]["BoardMerge"];
            /** Format: int32 */
            number: number;
            tags: string[];
            title: string;
            web_url: string;
            whole_feature: boolean;
        };
        BoardColumn: {
            /** Format: int32 */
            count: number;
            key: string;
        };
        BoardLane: {
            actions: string[];
            cards: components["schemas"]["BoardCard"][];
            collapsed: boolean;
            kind: string;
            merged_on: null | string;
            /** Format: int32 */
            number: null | number;
            progress: null | components["schemas"]["BoardProgress"];
            state: null | string;
            title: string;
            web_url: null | string;
        };
        BoardMerge: {
            base: string;
            /** Format: int32 */
            decisions: number;
            head_commit: string;
            /** Format: int32 */
            pull_request_number: number;
        };
        BoardProgress: {
            /** Format: int32 */
            merged: number;
            /** Format: int32 */
            total: number;
        };
        BudgetHold: {
            /** Format: int64 */
            budget: number;
            /** Format: date-time */
            lifts_at: string;
            sentence: string;
            /** Format: int64 */
            used: number;
        };
        CardCheck: {
            command: null | string;
            commit: string;
            /** Format: int32 */
            exit_code: number;
        };
        CardCiFailedJob: {
            answer?: null | string;
            lines: string;
            name: string;
            recognised: boolean;
            url: null | string;
        };
        CardCiFailure: {
            commit: string;
            current: boolean;
            jobs: components["schemas"]["CardCiFailedJob"][];
            /** Format: date-time */
            read_at: string;
        };
        CardCiRerun: {
            checks: string[];
            commit: string;
            outcome: string;
            /** Format: date-time */
            requested_at: string;
        };
        CardCounts: {
            /** Format: int32 */
            done: number;
            /** Format: int32 */
            in_progress: number;
            /** Format: int32 */
            needs_you: number;
            /** Format: int32 */
            queued: number;
        };
        CardFeature: {
            /** Format: int32 */
            number: number;
            title: string;
        };
        CardItem: {
            base: string;
            can_merge: boolean;
            /** Format: date-time */
            changed_at: string;
            check: components["schemas"]["CardCheck"];
            ci_failure: null | components["schemas"]["CardCiFailure"];
            ci_passed: boolean;
            decisions: components["schemas"]["OwnerDecision"][];
            head_commit: string;
            /** Format: int32 */
            number: number;
            /** Format: int32 */
            other_decisions: number;
            owner: string;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            /** Format: int32 */
            pull_request_number: number;
            /** Format: uri */
            pull_request_url: string;
            reason: null | string;
            review: null | components["schemas"]["CardItemReview"];
            screenshots: null | components["schemas"]["CardScreenshots"];
            summary: string;
            title: string;
            /** Format: uri */
            web_url: string;
        };
        CardItemReview: {
            /** Format: int32 */
            blocking: number;
            commit: string;
            summary: string;
            verdict: string;
        };
        CardList: {
            cards: components["schemas"]["CardView"][];
            features: components["schemas"]["FeatureView"][];
        };
        CardMerge: {
            approved: string;
            base: string;
            commit: string;
            /** Format: date-time */
            merged_at: string;
        };
        CardPullRequest: {
            /** Format: int32 */
            number: number;
            url: string;
        };
        CardQuestion: {
            answer: string;
            question: string;
            recommendation: string;
            recommended: boolean;
            why: string;
        };
        CardReadingView: {
            answered: boolean;
            commented: boolean;
            missing: string[];
            outcome: string;
            questions: components["schemas"]["CardQuestion"][];
            /** Format: date-time */
            read_at: string;
        };
        CardReply: {
            about: null | string;
            answer: string;
            to: null | string;
        };
        CardReview: {
            commit: string;
            current: boolean;
            findings: components["schemas"]["ReviewFinding"][];
            for_owner: components["schemas"]["ReviewOwnerView"][];
            posted: boolean;
            /** Format: date-time */
            reviewed_at: string;
            /** Format: uuid */
            run_id: string;
            summary: string;
            verdict: string;
        };
        CardRound: {
            comments: string[];
            fixed_commit: null | string;
            replies: components["schemas"]["CardReply"][];
            result: null | string;
            /** Format: uuid */
            review_after_run_id: null | string;
            /** Format: uuid */
            review_run_id: null | string;
            /** Format: int32 */
            round: null | number;
            /** Format: uuid */
            run_id: string;
        };
        CardRun: {
            auth_method: null | string;
            /** Format: int64 */
            cache_reads: null | number;
            check: null | components["schemas"]["RunCheck"];
            /** Format: int64 */
            duration_ms: null | number;
            /** Format: date-time */
            finished_at: null | string;
            has_log: boolean;
            head_commit: null | string;
            /** Format: uuid */
            id: string;
            in_card: null | boolean;
            kind: string;
            log_pruned: boolean;
            reason: null | string;
            result: null | string;
            /** Format: date-time */
            started_at: string;
            stderr_tail: null | string;
            /** Format: int64 */
            tokens: null | number;
            worker: string;
        };
        CardScreenshots: {
            commit: string;
            groups: components["schemas"]["ScreenshotGroup"][];
            note: null | string;
        };
        CardSentBack: {
            comments: string[];
            pull_request: components["schemas"]["CardPullRequest"];
            /** Format: int32 */
            times: number;
        };
        CardStoryView: {
            ci_failures: components["schemas"]["CardCiFailure"][];
            ci_reruns: components["schemas"]["CardCiRerun"][];
            earlier_readings: components["schemas"]["CardReadingView"][];
            feature: null | components["schemas"]["CardFeature"];
            merge: null | components["schemas"]["CardMerge"];
            /** Format: int32 */
            most_rounds: number;
            /** Format: int32 */
            number: number;
            owner_decisions: components["schemas"]["FeatureDecision"][];
            pull_request: null | components["schemas"]["CardPullRequest"];
            reading: null | components["schemas"]["CardReadingView"];
            reason: null | string;
            report: null | components["schemas"]["Report"];
            /** Format: uuid */
            report_run_id?: null | string;
            repository: string;
            reviews: components["schemas"]["CardReview"][];
            rounds: components["schemas"]["CardRound"][];
            run_now?: null | components["schemas"]["RunNowState"];
            runs: components["schemas"]["CardRun"][];
            screenshots: null | components["schemas"]["CardScreenshots"];
            state: string;
            title: string;
            web_url: string;
        };
        CardView: {
            /** Format: date-time */
            changed_at: string;
            /** Format: int32 */
            number: number;
            priority: string;
            reason: null | string;
            state: string;
            title: string;
            waits_for: string[];
            web_url: string;
        };
        CheckResult: {
            /** Format: int32 */
            exit_code: null | number;
            failures?: null | string;
            output: null | string;
        };
        ClaudeLoginRequest: {
            token: null | string;
        };
        /** @enum {unknown} */
        ClaudeLoginState: "none" | "ok" | "due_soon" | "expired";
        ClaudeLoginStatus: {
            /** Format: date-time */
            given_at: null | string;
            /** Format: date-time */
            renew_by: null | string;
            set: boolean;
            state: components["schemas"]["ClaudeLoginState"];
        };
        /** @enum {unknown} */
        CodeHostMode: "fake" | "github";
        ConnectRequest: {
            /** Format: int64 */
            installation_id: null | number;
            /** Format: int64 */
            repository_id: null | number;
        };
        Connectable: {
            /** Format: uri */
            install_url: string;
            installations: components["schemas"]["ConnectableInstallation"][];
        };
        ConnectableInstallation: {
            account: string;
            /** Format: int64 */
            id: number;
            repositories: components["schemas"]["ConnectableRepository"][];
        };
        ConnectableRepository: {
            connected: boolean;
            /** Format: int64 */
            id: number;
            name: string;
            owner: string;
        };
        Copy: {
            address: null | string;
            /** Format: date-time */
            asked_at: string;
            borrows: boolean;
            /** Format: date-time */
            close_at: null | string;
            commit: string;
            /** Format: date-time */
            commit_at?: null | string;
            commit_title?: null | string;
            /** Format: date-time */
            ended_at: null | string;
            /** Format: int32 */
            feature: number;
            feature_title: string;
            /** Format: uuid */
            id: string;
            /** Format: date-time */
            latest_close_at?: null | string;
            login?: null | components["schemas"]["ProjectLogin"];
            machine: null | string;
            problem: null | string;
            project: string;
            /** Format: uuid */
            project_id: string;
            state: string;
            /** Format: date-time */
            up_at: null | string;
            waits_for_place: boolean;
        };
        CopyNodeFailedRequest: {
            reason: null | string;
        };
        CopyRun: {
            has_log: boolean;
            /** Format: uuid */
            id: string;
            log_pruned: boolean;
        };
        DecisionAnswer: {
            answer: string;
            /** Format: date-time */
            answered_at: string;
        };
        DecisionIssueAnswer: {
            comment: null | string;
        };
        DecisionItem: {
            alternative: null | string;
            /** Format: int32 */
            card_number: number;
            card_title: string;
            /** Format: uri */
            card_url: string;
            chosen: string;
            /** Format: uuid */
            id: string;
            /** Format: int32 */
            issue_number: number;
            /** Format: uri */
            issue_url: string;
            /** Format: date-time */
            opened_at: string;
            owner: string;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            /** Format: int32 */
            pull_request_number: number;
            /** Format: uri */
            pull_request_url: string;
            question: null | string;
            reviewer_view: null | string;
            why: null | string;
        };
        DevFlowStatus: {
            code_host: components["schemas"]["CodeHostMode"];
            github: components["schemas"]["GitHubLinkStatus"];
        };
        DisplayData: {
            claude_login: components["schemas"]["ClaudeLoginState"];
            needs: components["schemas"]["DisplayNeeds"];
            needs_relink: boolean;
            /** Format: int32 */
            projects: number;
            recent: components["schemas"]["DisplayHappening"][];
            stale: boolean;
            week: components["schemas"]["DisplayDay"][];
            workers: components["schemas"]["DisplayProject"][];
        };
        DisplayDay: {
            /** Format: int32 */
            cards: number;
            /** Format: date */
            day: string;
        };
        DisplayHappening: {
            /** Format: date-time */
            at: string;
            /** Format: int32 */
            count: number;
            kind: string;
            path: string;
            project: string;
            title: null | string;
        };
        DisplayNeed: {
            feature: null | string;
            kind: string;
            path: string;
            project: string;
            title: string;
        };
        DisplayNeeds: {
            /** Format: int32 */
            count: number;
            first: components["schemas"]["DisplayNeed"][];
        };
        DisplayProject: {
            /** Format: int32 */
            next: number;
            path: string;
            project: string;
            rows: components["schemas"]["DisplayWorker"][];
        };
        DisplayWorker: {
            /** Format: int32 */
            count: number;
            doing: null | string;
            feature: null | string;
            path: string;
            reason: null | string;
            /** Format: date-time */
            since: null | string;
            state: string;
            title: null | string;
            /** Format: date-time */
            until: null | string;
        };
        EnrollAnswer: {
            key: string;
            /** Format: uuid */
            machine_id: string;
        };
        EnrollRequest: {
            arch: null | string;
            code: null | string;
            name: null | string;
            os: null | string;
        };
        FailingProject: {
            /** Format: int32 */
            failures: number;
            message: string;
            owner: string;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            reason: string;
            /** Format: date-time */
            since: string;
            /** Format: date-time */
            wait_until: string;
        };
        FeatureBranch: {
            commit: null | string;
            name: string;
        };
        FeatureCard: {
            /** Format: int64 */
            cache_reads: number;
            can_send_back: boolean;
            decisions: components["schemas"]["FeatureDecision"][];
            /** Format: int32 */
            fix_rounds: number;
            /** Format: int32 */
            number: number;
            pull_request: null | components["schemas"]["CardPullRequest"];
            reason: null | string;
            screenshots: null | components["schemas"]["CardScreenshots"];
            sent_back: null | components["schemas"]["CardSentBack"];
            state: string;
            title: string;
            /** Format: int64 */
            tokens: number;
            web_url: string;
        };
        FeatureDecision: {
            alternative: string;
            answer: null | components["schemas"]["DecisionAnswer"];
            chosen: string;
            /** Format: int32 */
            position: number;
            question: null | string;
            reviewer_view: null | string;
            /** Format: uuid */
            run_id: string;
            why: string;
        };
        FeatureDecisionItem: {
            alternative: null | string;
            /** Format: date-time */
            at: string;
            can_send_back: boolean;
            /** Format: int32 */
            card_number: number;
            card_title: string;
            chosen: string;
            /** Format: int32 */
            feature_number: number;
            feature_title: string;
            owner: string;
            /** Format: int32 */
            position: number;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            question: null | string;
            reviewer_view: null | string;
            /** Format: uuid */
            run_id: string;
            why: null | string;
        };
        FeatureItem: {
            /** Format: date-time */
            changed_at: string;
            ci_failure: null | components["schemas"]["CardCiFailure"];
            merge: null | components["schemas"]["FeatureMergeOffer"];
            /** Format: int32 */
            number: number;
            owner: string;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            /** Format: int32 */
            pull_request_number: null | number;
            /** Format: uri */
            pull_request_url: null | string;
            reason: null | string;
            review: null | components["schemas"]["FeatureItemReview"];
            state: string;
            title: string;
            /** Format: int32 */
            unanswered: number;
            /** Format: uri */
            web_url: string;
        };
        FeatureItemReview: {
            /** Format: int32 */
            blocking: number;
            commit: string;
            summary: string;
            verdict: string;
        };
        FeatureMergeConfirmation: {
            head_commit: string;
            into: string;
            /** Format: int32 */
            number: number;
            open_findings: components["schemas"]["ReviewFinding"][];
            pull_request: components["schemas"]["CardPullRequest"];
            review: string;
            title: string;
            /** Format: int32 */
            unanswered: number;
        };
        FeatureMergeOffer: {
            head_commit: string;
            into: string;
        };
        FeatureOwnerStep: {
            done: boolean;
            /** Format: int32 */
            number: number;
            title: string;
        };
        FeatureProgress: {
            /** Format: int32 */
            landed: number;
            /** Format: int32 */
            number: number;
            title: string;
            /** Format: int32 */
            total: number;
        };
        FeatureStoryView: {
            branch: null | components["schemas"]["FeatureBranch"];
            /** Format: int64 */
            cache_reads: number;
            cards: components["schemas"]["FeatureCard"][];
            ci_failures: components["schemas"]["CardCiFailure"][];
            ci_reruns: components["schemas"]["CardCiRerun"][];
            default_branch: null | string;
            /** Format: int32 */
            fix_rounds: number;
            merge: null | components["schemas"]["FeatureMergeOffer"];
            /** Format: int32 */
            most_rounds: number;
            /** Format: int32 */
            number: number;
            owner_steps: components["schemas"]["FeatureOwnerStep"][];
            pull_request: null | components["schemas"]["CardPullRequest"];
            reason: null | string;
            repository: string;
            reviews: components["schemas"]["CardReview"][];
            rounds: components["schemas"]["CardRound"][];
            run_now?: null | components["schemas"]["RunNowState"];
            runs: components["schemas"]["CardRun"][];
            state: string;
            stopped_by_owner: boolean;
            title: string;
            /** Format: int64 */
            tokens: number;
            try?: null | components["schemas"]["FeatureTry"];
            web_url: string;
        };
        FeatureTry: {
            /** Format: int32 */
            behind?: null | number;
            borrows: boolean;
            copy: null | components["schemas"]["Copy"];
            first: boolean;
            log_tail: string[];
            offered: boolean;
            other: null | components["schemas"]["OtherCopy"];
            run: null | components["schemas"]["CopyRun"];
            waits_for: null | string;
        };
        FeatureView: {
            cards: components["schemas"]["CardView"][];
            /** Format: date-time */
            changed_at: string;
            /** Format: int32 */
            number: number;
            priority: string;
            reason: null | string;
            state: string;
            title: string;
            web_url: string;
        };
        /** @enum {unknown} */
        GitHubLinkState: "none" | "linked" | "needs_relink";
        GitHubLinkStatus: {
            login: null | string;
            state: components["schemas"]["GitHubLinkState"];
        };
        GivenAnswer: {
            accept: null | boolean;
            text: null | string;
        };
        Health: {
            status: string;
        };
        HelloRequest: {
            base_image: null | string;
            name: null | string;
            recipe_version: null | string;
            /** Format: uuid */
            worker_id: null | string;
        };
        HttpValidationProblemDetails: {
            detail?: null | string;
            errors?: {
                [key: string]: string[];
            };
            instance?: null | string;
            /** Format: int32 */
            status?: null | number;
            title?: null | string;
            type?: null | string;
        };
        Job: {
            base: string;
            branch: string;
            brief: string;
            card: null | components["schemas"]["JobCard"];
            check: string;
            /** @default off */
            ci_changes: string;
            committer: components["schemas"]["JobCommitter"];
            credential: null | components["schemas"]["JobCredential"];
            /** Format: uuid */
            job_id: string;
            kind: string;
            limits: components["schemas"]["JobLimits"];
            model: string;
            /** @default  */
            pictures: string;
            push_key: string;
            /** Format: date-time */
            push_key_expires_at: string;
            report_schema: components["schemas"]["JsonElement"];
            repository: components["schemas"]["JobRepository"];
            /** @default  */
            start: string;
            to_check?: null | components["schemas"]["JobCheck"];
            to_fix?: null | components["schemas"]["JobFix"];
            to_read?: null | components["schemas"]["JobRead"];
            to_recheck?: null | components["schemas"]["JobRecheck"];
            to_resolve?: null | components["schemas"]["JobConflict"];
            to_review?: null | components["schemas"]["JobReview"];
            to_review_feature?: null | components["schemas"]["JobFeatureReview"];
            to_try?: null | components["schemas"]["JobTry"];
            /** @default  */
            url: string;
            values?: null | components["schemas"]["JobValue"][];
        };
        JobCard: {
            body: string;
            /** Format: int32 */
            number: number;
            title: string;
        };
        JobCheck: {
            commit: string;
            version: string;
        };
        JobCommitter: {
            email: string;
            name: string;
        };
        JobConflict: {
            default_commit: string;
            feature_commit: string;
        };
        JobCredential: {
            kind: string;
            secret: string;
        };
        JobFeatureCard: {
            handover: string;
            /** Format: int32 */
            number: number;
            summary: null | string;
            title: string;
            verdict: null | string;
        };
        JobFeatureCheck: {
            command: string;
            commit: string;
            /** Format: int32 */
            exit_code: number;
            output: string;
        };
        JobFeatureReview: {
            cards: components["schemas"]["JobFeatureCard"][];
            check: null | components["schemas"]["JobFeatureCheck"];
            commit: string;
            earlier?: null | components["schemas"]["JobRound"][];
            remerge_diff: null | string;
        };
        JobFix: {
            commit: string;
            /** Format: int32 */
            round: null | number;
        };
        JobLimits: {
            /** Format: double */
            budget_usd: number;
            /** Format: int32 */
            check_minutes?: null | number;
            /** Format: int32 */
            minutes: number;
            /** Format: int32 */
            turns: number;
        };
        JobRead: {
            cards: components["schemas"]["JobCard"][];
        };
        JobRecheck: {
            commit: string;
        };
        JobRepository: {
            /** Format: uri */
            clone_address: string;
            default_branch: string;
            name: string;
            owner: string;
        };
        JobReview: {
            check: components["schemas"]["CheckResult"];
            commit: string;
            earlier: components["schemas"]["JobRound"][];
            report: components["schemas"]["JsonElement"];
            screenshots?: null | components["schemas"]["ResultScreenshots"];
        };
        JobRound: {
            ci_jobs?: null | components["schemas"]["JobRoundCiJob"][];
            comments: components["schemas"]["JobRoundComment"][];
            findings: components["schemas"]["JobRoundFinding"][];
            fixed_commit: string;
            replies: components["schemas"]["JsonElement"];
            reviewed_commit: null | string;
            /** Format: int32 */
            round: null | number;
            summary: null | string;
            verdict: null | string;
        };
        JobRoundCiJob: {
            label: string;
            lines: string;
            name: string;
        };
        JobRoundComment: {
            label: string;
            text: string;
        };
        JobRoundFinding: {
            blocking: boolean;
            file: string;
            label: string;
            /** Format: int32 */
            line: number;
            what: string;
            why: string;
        };
        JobTry: {
            commit: string;
            origin: string;
        };
        JobValue: {
            name: string;
            value: string;
        };
        JsonElement: unknown;
        KeepFreeRequest: {
            /** Format: double */
            keep_free_gb: null | number;
        };
        KeyState: {
            /** Format: int32 */
            cap: number;
            sentence: string;
            spend: string;
            /** Format: double */
            spent: number;
            /** Format: date-time */
            until: null | string;
        };
        LaterStep: {
            /** Format: int32 */
            feature_number: null | number;
            /** Format: int32 */
            number: number;
            owner: string;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            title: string;
            waits: string;
            /** Format: uri */
            web_url: string;
        };
        LinkStarted: {
            /** Format: uri */
            authorize_url: string;
        };
        ListedProject: {
            /** Format: date-time */
            created_at: string;
            /** Format: uuid */
            id: string;
            /** Format: int64 */
            installation_id: number;
            /** Format: date-time */
            last_read_at: null | string;
            name: string;
            owner: string;
            /** Format: date-time */
            paused_at: null | string;
            /** Format: int64 */
            repository_id: number;
            summary: components["schemas"]["ProjectSummary"];
        };
        LogAnswer: {
            stop: boolean;
        };
        LogLine: {
            /** Format: date-time */
            at: null | string;
            kind: null | string;
            /** Format: int64 */
            seq: null | number;
            text: null | string;
        };
        LogRequest: {
            lines: null | components["schemas"]["LogLine"][];
            usage?: null | components["schemas"]["LogUsage"];
            /** Format: uuid */
            worker_id: null | string;
        };
        LogUsage: {
            /** Format: int64 */
            cache_creation_input_tokens: null | number;
            /** Format: int64 */
            cache_read_input_tokens: null | number;
            /** Format: int64 */
            input_tokens: null | number;
            /** Format: int64 */
            output_tokens: null | number;
        };
        Machine: {
            arch: string;
            docker: null | string;
            /** Format: int64 */
            docker_memory_bytes: null | number;
            /** Format: uuid */
            id: string;
            /** Format: int32 */
            keep_free_gb: number;
            /** Format: date-time */
            last_seen_at: string;
            /** Format: int32 */
            memory_placed_gb: number;
            name: string;
            online: boolean;
            os: string;
            program_current: null | boolean;
            program_version: null | string;
            update_problem: null | string;
        };
        MachineContainer: {
            base_image: null | string;
            recipe_version: null | string;
            /** Format: uuid */
            slot_id: null | string;
            state: null | string;
        };
        MachineEnrollment: {
            code: string;
            command: string;
            /** Format: date-time */
            expires_at: string;
            local_command: string;
        };
        MachineHelloAnswer: {
            release: string;
        };
        MachineHelloRequest: {
            arch: null | string;
            docker: null | string;
            /** Format: int64 */
            docker_memory_bytes?: null | number;
            name: null | string;
            os: null | string;
            program_version: null | string;
            update_problem?: null | string;
        };
        MachineSlot: {
            busy: boolean;
            /** Format: uuid */
            copy?: null | string;
            /** Format: uuid */
            id: string;
            kind: string;
            /** Format: int32 */
            memory_gb: number;
            /** Format: int32 */
            number: number;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            recipe_version: null | string;
            /** @default false */
            retry: boolean;
            /** Format: uuid */
            trial?: null | string;
            wanted: boolean;
        };
        MachineSlotReport: {
            address?: null | string;
            problem: null | string;
            /** Format: uuid */
            slot_id: null | string;
            state: null | string;
        };
        MachineSyncAnswer: {
            base_image: string;
            slots: components["schemas"]["MachineSlot"][];
        };
        MachineSyncRequest: {
            containers: null | components["schemas"]["MachineContainer"][];
            listed: null | boolean;
            slots?: null | components["schemas"]["MachineSlotReport"][];
        };
        MergeRequest: {
            head_commit: null | string;
        };
        NextCard: {
            /** Format: int32 */
            feature: null | number;
            job: null | string;
            link: null | string;
            /** Format: int32 */
            link_card: null | number;
            /** Format: int32 */
            number: number;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            reason: null | string;
            run_now: boolean;
            state: string;
            title: string;
        };
        NextJobRequest: {
            /** Format: uuid */
            worker_id: null | string;
        };
        OtherCopy: {
            /** Format: int32 */
            feature: number;
            feature_title: string;
            project: string;
            /** Format: uuid */
            project_id: string;
            state: string;
        };
        OwnItem: components["schemas"]["OwnItemProjectStoppedItem"] | components["schemas"]["OwnItemBudgetReachedItem"];
        OwnItemBudgetReachedItem: {
            /** Format: int64 */
            budget: number;
            /** @enum {string} */
            kind?: "budget_reached";
            /** Format: date-time */
            lifts_at: string;
            owner: string;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            time_zone: string;
            /** Format: int64 */
            used: number;
        };
        OwnItemProjectStoppedItem: {
            activity_type: string;
            actor: null | string;
            branch: string;
            commit: string;
            /** Format: uri */
            commit_url: string;
            /** @enum {string} */
            kind?: "project_stopped";
            /** Format: date-time */
            landed_at: string;
            owner: string;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            /** Format: date-time */
            stopped_at: string;
        };
        OwnerDecision: {
            alternative: null | string;
            chosen: string;
            question: null | string;
            why: null | string;
        };
        PauseRequest: {
            paused: null | boolean;
        };
        Placement: {
            /** Format: uuid */
            machine_id: string;
            name: string;
            online: boolean;
            /** Format: int32 */
            workers: number;
        };
        PlacementRequest: {
            /** Format: uuid */
            machine_id: null | string;
            /** Format: double */
            workers: null | number;
        };
        ProblemDetails: {
            detail?: null | string;
            instance?: null | string;
            /** Format: int32 */
            status?: null | number;
            title?: null | string;
            type?: null | string;
        };
        ProgressRequest: {
            state: null | string;
            /** Format: uuid */
            worker_id: null | string;
        };
        Project: {
            /** Format: date-time */
            created_at: string;
            /** Format: uuid */
            id: string;
            /** Format: int64 */
            installation_id: number;
            name: string;
            owner: string;
            /** Format: int64 */
            repository_id: number;
        };
        ProjectFreshness: {
            failing: boolean;
            /** Format: uuid */
            id: string;
            /** Format: date-time */
            last_success_at: null | string;
            name: string;
            owner: string;
            stale: boolean;
        };
        ProjectList: {
            projects: components["schemas"]["ListedProject"][];
        };
        ProjectLogin: {
            password: string;
            user: string;
        };
        ProjectSchedules: {
            /** Format: date-time */
            next_start: null | string;
            /** Format: date-time */
            running_until: null | string;
            runs_by: string;
            schedules: components["schemas"]["ScheduleEntry"][];
            time_zone: string;
        };
        ProjectSettings: {
            /** @enum {string} */
            actions_grant: "granted" | "not_granted" | "unread";
            /** @default false */
            agents_change_ci: boolean;
            /** Format: int32 */
            api_daily_usd?: null | number;
            attention_label: string;
            /**
             * Format: int32
             * @default 30
             */
            check_minutes: number;
            /** @enum {string} */
            ci_grant: "granted" | "not_granted" | "unread";
            /** Format: int64 */
            daily_token_budget: null | number;
            /** Format: int32 */
            fix_rounds_card: number;
            /** Format: int32 */
            fix_rounds_feature: number;
            hold_label: string;
            model_building: string;
            model_reading: string;
            model_reviewing: string;
            owner_task_label: string;
            pickup_label: string;
            /** @enum {string} */
            preset: "fully_automatic" | "guided" | "only_i_merge" | "custom";
            questions: boolean;
            /** @default true */
            rerun_failed_ci: boolean;
            review_label: string;
            /** Format: int32 */
            run_budget_usd: number;
            /** Format: int32 */
            run_minutes: number;
            /** Format: int32 */
            run_turns: number;
            runs_on: string;
            trusted_logins: components["schemas"]["TrustedLogin"][];
            wait_paths: string[];
            wait_when_decision: boolean;
            wait_when_marked: boolean;
            wait_when_paths: boolean;
            waits_for_owner: string;
            /**
             * Format: int32
             * @default 2
             */
            worker_memory_gb: number;
        };
        ProjectSetup: {
            can_send_back: boolean;
            check: null | components["schemas"]["SetupCheck"];
            /** Format: date-time */
            check_started_at: null | string;
            check_worker: null | string;
            checking: boolean;
            placed: boolean;
            problem: null | string;
            proposal: null | components["schemas"]["SetupProposal"];
            settings_waits: boolean;
            setup: null | components["schemas"]["SetupRun"];
            setup_machine: null | string;
            state: string;
            steps: components["schemas"]["SetupStep"][];
        };
        ProjectSummary: {
            cards: components["schemas"]["CardCounts"];
            feature: null | components["schemas"]["FeatureProgress"];
            setting_up: null | components["schemas"]["SetupProgress"];
            workers: components["schemas"]["WorkersHealth"];
        };
        ProjectValueList: {
            done: boolean;
            values: components["schemas"]["ProjectValueName"][];
        };
        ProjectValueName: {
            asked: boolean;
            name: string;
            problem: null | string;
            /** Format: date-time */
            set_at: null | string;
            why: null | string;
        };
        ProjectValueRequest: {
            value: null | string;
        };
        PushKeyAnswer: {
            /** Format: date-time */
            expires_at: string;
            push_key: string;
        };
        PushKeyRequest: {
            /** Format: uuid */
            worker_id: null | string;
        };
        QuestionCard: {
            feature: null | components["schemas"]["CardFeature"];
            /** Format: uuid */
            id: string;
            /** Format: int32 */
            number: number;
            owner: string;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            questions: components["schemas"]["ReadingQuestion"][];
            /** Format: date-time */
            read_at: string;
            /** Format: uuid */
            reading_id: string;
            title: string;
            /** Format: uri */
            web_url: string;
        };
        ReadingQuestion: {
            question: string;
            recommendation: string;
            why: string;
        };
        RefusedCard: {
            missing: string[];
            /** Format: int32 */
            number: number;
            owner: string;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            /** Format: date-time */
            refused_at: string;
            title: string;
            /** Format: uri */
            web_url: string;
        };
        Report: {
            decisions: components["schemas"]["ReportDecision"][];
            follow_ups: string[];
            handover: string;
            installed: string[];
            outcome: components["schemas"]["ReportOutcome"];
            pages: components["schemas"]["ReportPage"][];
            pictures: string[];
            replies: components["schemas"]["ReportReply"][];
            stopped_reason: string;
            summary: string;
            tasks: components["schemas"]["ReportTask"][];
            tests: components["schemas"]["ReportTest"][];
        };
        ReportDecision: {
            alternative: string;
            chosen: string;
            for_owner: boolean;
            question: null | string;
            why: string;
        };
        /** @enum {unknown} */
        ReportOutcome: "done" | "stopped";
        ReportPage: {
            looked: boolean;
            path: string;
            why: string;
        };
        ReportReply: {
            answer: string;
            to: string;
        };
        ReportTask: {
            done: boolean;
            text: string;
        };
        ReportTest: {
            result: string;
            what: string;
        };
        ResultPicture: {
            name: null | string;
            /** Format: byte */
            png: null | string;
        };
        ResultRequest: {
            auth_method: null | string;
            branch: null | string;
            check: null | components["schemas"]["CheckResult"];
            /** Format: int64 */
            duration_ms: null | number;
            failure: null | components["schemas"]["RunFailure"];
            head_commit: null | string;
            outcome: null | string;
            permission_denials?: unknown;
            pictures?: null | components["schemas"]["ResultPicture"][];
            remerge_diff?: null | string;
            report: null | components["schemas"]["JsonElement"];
            screenshots?: null | components["schemas"]["ResultScreenshots"];
            stderr: null | string;
            usage: null | components["schemas"]["JsonElement"];
            /** Format: uuid */
            worker_id: null | string;
        };
        ResultScreenshots: {
            names: null | string[];
            note: null | string;
        };
        ResumeRequest: {
            commit: null | string;
        };
        ReviewFinding: {
            blocking: boolean;
            file: string;
            /** Format: int32 */
            line: number;
            what: string;
            why: string;
        };
        ReviewOwnerView: {
            decision: string;
            view: string;
        };
        RunCheck: {
            /** Format: int32 */
            exit_code: null | number;
            failures: null | string;
            output: string;
            own_recipe: boolean;
            trial: null | components["schemas"]["RunTrial"];
        };
        RunFailure: {
            in_card: null | boolean;
            reason: null | string;
            /** Format: date-time */
            resets_at?: null | string;
            timed_out?: null | boolean;
        };
        RunLogLine: {
            /** Format: date-time */
            at: string;
            kind: string;
            /** Format: int64 */
            seq: number;
            text: string;
        };
        RunLogPage: {
            lines: components["schemas"]["RunLogLine"][];
            more: boolean;
        };
        RunNowState: {
            on: boolean;
            outside_schedule: boolean;
            something_to_run: boolean;
        };
        RunSettingsRequest: {
            /** Format: double */
            api_daily_usd: null | number;
            /** Format: int64 */
            daily_token_budget: null | number;
            model_building: null | string;
            model_reading: null | string;
            model_reviewing: null | string;
            /** Format: double */
            run_budget_usd: null | number;
        };
        RunTrial: {
            has_log: boolean;
            /** Format: uuid */
            run_id: null | string;
            state: string;
        };
        RunningCopy: {
            address: null | string;
            /** Format: int32 */
            feature: number;
            feature_title: string;
            project: string;
            /** Format: uuid */
            project_id: string;
            state: string;
        };
        RunningList: {
            /** Format: int32 */
            busy_workers: number;
            copy?: null | components["schemas"]["RunningCopy"];
            next: components["schemas"]["NextCard"][];
            /** Format: int32 */
            next_more: number;
            runs: components["schemas"]["RunningRun"][];
        };
        RunningRun: {
            /** Format: int64 */
            cache_reads: number;
            /** Format: int32 */
            card_number: null | number;
            /** Format: int32 */
            feature_number: null | number;
            feature_title: null | string;
            /** Format: int32 */
            fix_round: null | number;
            kind: string;
            model: null | string;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            /** Format: uuid */
            run_id: string;
            /** Format: date-time */
            started_at: string;
            state: string;
            stopping: boolean;
            title: null | string;
            /** Format: int64 */
            tokens: number;
            /** Format: uuid */
            worker_id: string;
            worker_name: string;
        };
        ScheduleEntry: {
            active: boolean;
            days: string[];
            from: string;
            /** Format: uuid */
            id: string;
            name: string;
            to: string;
        };
        ScheduleRequest: {
            runs_by: null | string;
            schedules: null | components["schemas"]["ScheduleWindowRequest"][];
        };
        ScheduleWindowRequest: {
            active: null | boolean;
            days: null | string[];
            from: null | string;
            /** Format: uuid */
            id: null | string;
            name: null | string;
            to: null | string;
        };
        ScreenshotGroup: {
            images: string[];
            name: string;
        };
        SendBackRequest: {
            comment: null | string;
        };
        SettingsRequest: {
            agents_change_ci: boolean;
            /** Format: double */
            api_daily_usd?: null | number;
            attention_label: null | string;
            /** Format: int32 */
            check_minutes: null | number;
            /** Format: int64 */
            daily_token_budget: null | number;
            /** Format: int32 */
            fix_rounds_card: null | number;
            /** Format: int32 */
            fix_rounds_feature: null | number;
            hold_label: null | string;
            model_building: null | string;
            model_reading: null | string;
            model_reviewing: null | string;
            owner_task_label: null | string;
            pickup_label: null | string;
            questions: null | boolean;
            rerun_failed_ci: boolean;
            review_label: null | string;
            /** Format: double */
            run_budget_usd: null | number;
            /** Format: int32 */
            run_minutes: null | number;
            /** Format: int32 */
            run_turns: null | number;
            runs_on: null | string;
            trusted_logins: null | string[];
            wait_paths: null | string[];
            wait_when_decision: null | boolean;
            wait_when_marked: null | boolean;
            wait_when_paths: null | boolean;
            waits_for_owner: null | string;
        };
        SetupCheck: {
            again_asked: boolean;
            /** Format: date-time */
            checked_at: string;
            commit: string;
            /** Format: int32 */
            exit_code: number;
            /** Format: uuid */
            id: string;
            output: string;
            passed: boolean;
            pictures: string[];
            pictures_note: null | string;
            version: string;
        };
        SetupMergeRequest: {
            head_commit: null | string;
        };
        /** @enum {unknown} */
        SetupPreset: "fully_automatic" | "guided" | "only_i_merge";
        SetupProgress: {
            /** Format: int32 */
            done: number;
            /** Format: int32 */
            total: number;
        };
        SetupProject: {
            /** Format: date-time */
            checked_at: string;
            /** Format: int32 */
            exit_code: number;
            owner: string;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            state: string;
            version: string;
        };
        SetupProposal: {
            /** Format: int32 */
            check_minutes: null | number;
            paths: string[];
            preset: components["schemas"]["SetupPreset"];
            why: string;
        };
        SetupReport: {
            decisions: components["schemas"]["ReportDecision"][];
            handover: string;
            proposed: components["schemas"]["SetupProposal"];
            replies: components["schemas"]["ReportReply"][];
            summary: string;
            unsettled: components["schemas"]["SetupUnsettled"][];
            variables: components["schemas"]["SetupVariable"][];
        };
        SetupReview: {
            /** Format: int32 */
            blocking: number;
            commit: string;
            summary: string;
            verdict: string;
        };
        SetupRun: {
            branch: string;
            head_commit: null | string;
            /** Format: int32 */
            number: number;
            /** Format: int32 */
            pull_request_number: null | number;
            pull_request_url: null | string;
            reason: null | string;
            report: null | components["schemas"]["SetupReport"];
            review: null | components["schemas"]["SetupReview"];
            running: boolean;
            sent_back: boolean;
            state: string;
            trial?: null | components["schemas"]["SetupTrial"];
        };
        SetupRunAgainRequest: {
            comment: null | string;
        };
        SetupRunItem: {
            /** Format: date-time */
            changed_at: string;
            head_commit: null | string;
            owner: string;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            /** Format: int32 */
            pull_request_number: null | number;
            /** Format: uri */
            pull_request_url: null | string;
            reason: null | string;
            state: string;
        };
        SetupSendBackRequest: {
            comment: null | string;
        };
        SetupStep: {
            done: boolean;
            step: string;
        };
        SetupTrial: {
            commit: string;
            /** Format: date-time */
            ended_at: null | string;
            /** Format: int32 */
            exit_code: null | number;
            /** Format: int32 */
            minutes: null | number;
            output: null | string;
            /** Format: date-time */
            started_at: null | string;
            state: string;
            worker: null | string;
        };
        SetupUnsettled: {
            detail: string;
            kind: components["schemas"]["SetupUnsettledKind"];
        };
        /** @enum {unknown} */
        SetupUnsettledKind: "real_secret" | "containers_in_tests" | "macos_needed" | "other";
        SetupVariable: {
            name: string;
            why: string;
        };
        SlotKeyAnswer: {
            key: string;
        };
        SlotStatus: {
            /** Format: uuid */
            id: string;
            kind: string;
            machine_name: string;
            /** Format: int32 */
            number: number;
            problem: null | string;
            state: null | string;
            wanted: boolean;
        };
        SseItemOfRunLogLine: {
            data?: components["schemas"]["RunLogLine"];
            event_id?: null | string;
            event_type?: null | string;
            reconnection_interval?: null | string;
        };
        SseItemOfRunningList: {
            data?: components["schemas"]["RunningList"];
            event_id?: null | string;
            event_type?: null | string;
            reconnection_interval?: null | string;
        };
        StepFeature: {
            /** Format: int32 */
            number: number;
            title: string;
        };
        StepItem: {
            /** Format: int32 */
            feature_number: null | number;
            /** Format: int32 */
            number: number;
            owner: string;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            title: string;
            /** Format: uri */
            web_url: string;
        };
        StepView: {
            done: boolean;
            feature: null | components["schemas"]["StepFeature"];
            not_trusted: null | string;
            /** Format: int32 */
            number: number;
            owner: string;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            text: null | string;
            title: string;
            waits: null | string;
            /** Format: uri */
            web_url: string;
        };
        StopNowAnswer: {
            /** Format: int32 */
            stopped: number;
        };
        StoppedCard: {
            /** Format: int32 */
            feature_number: null | number;
            /** Format: int32 */
            number: number;
            owner: string;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            /** Format: uri */
            pull_request_url: null | string;
            reason: string;
            /** Format: date-time */
            stopped_at: string;
            stopped_by_owner: boolean;
            title: string;
            /** Format: uri */
            web_url: string;
        };
        StoppedFeature: {
            /** Format: int32 */
            number: number;
            owner: string;
            /** Format: uuid */
            project_id: string;
            project_name: string;
            reason: string;
            state: string;
            /** Format: date-time */
            stopped_at: string;
            title: string;
            /** Format: uri */
            web_url: string;
        };
        /** Format: binary */
        Stream: string;
        TailscaleKeyAnswer: {
            key: string;
            url: string;
        };
        TailscaleKeyRequest: {
            key: null | string;
        };
        TailscaleKeyStatus: {
            /** Format: date-time */
            given_at: null | string;
            set: boolean;
        };
        TimeZoneAnswer: {
            time_zone: string;
        };
        TimeZoneRequest: {
            time_zone: null | string;
        };
        TrialBuildFailedRequest: {
            output: null | string;
        };
        TrustedLogin: {
            login: string;
            mine: boolean;
        };
        UsageCard: {
            /** Format: int64 */
            agent_ms: number;
            /** Format: int64 */
            cache_reads: number;
            /** Format: int64 */
            elapsed_ms: number;
            /** Format: int32 */
            fix_rounds: number;
            /** Format: int32 */
            number: number;
            /** Format: int32 */
            runs: number;
            /** Format: int32 */
            sent_back: number;
            title: null | string;
            /** Format: int64 */
            tokens: number;
        };
        UsageDay: {
            /** Format: double */
            api_key_usd?: null | number;
            /** Format: date */
            date: string;
            /** Format: int32 */
            runs: number;
            /** Format: int64 */
            tokens: number;
        };
        UsageFeature: {
            /** Format: int64 */
            agent_ms: number;
            /** Format: int64 */
            cache_reads: number;
            cards: components["schemas"]["UsageCard"][];
            /** Format: int64 */
            elapsed_ms: number;
            /** Format: int32 */
            fix_rounds: number;
            /** Format: int32 */
            number: number;
            own: null | components["schemas"]["UsageFigures"];
            /** Format: int32 */
            runs: number;
            /** Format: int32 */
            sent_back: number;
            title: string;
            /** Format: int64 */
            tokens: number;
        };
        UsageFigures: {
            /** Format: int64 */
            agent_ms: number;
            /** Format: int64 */
            cache_reads: number;
            /** Format: int32 */
            runs: number;
            /** Format: int64 */
            tokens: number;
        };
        UsageProject: {
            /** Format: int64 */
            agent_ms: number;
            /** Format: int64 */
            cache_reads: number;
            cards: components["schemas"]["UsageCard"][];
            days: components["schemas"]["UsageDay"][];
            features: components["schemas"]["UsageFeature"][];
            /** Format: uuid */
            id: string;
            name: string;
            /** Format: int32 */
            runs: number;
            setting_up: null | components["schemas"]["UsageFigures"];
            /** Format: int64 */
            tokens: number;
        };
        UsageView: {
            period: string;
            projects: components["schemas"]["UsageProject"][];
        };
        WaitingList: {
            cards: components["schemas"]["CardItem"][];
            /** Format: int32 */
            count: number;
            decisions: components["schemas"]["DecisionItem"][];
            failing_projects: components["schemas"]["FailingProject"][];
            feature_decisions: components["schemas"]["FeatureDecisionItem"][];
            features: components["schemas"]["FeatureItem"][];
            later: components["schemas"]["LaterStep"][];
            needs_relink: boolean;
            own_items: components["schemas"]["OwnItem"][];
            projects: components["schemas"]["ProjectFreshness"][];
            question_cards: components["schemas"]["QuestionCard"][];
            refused_cards: components["schemas"]["RefusedCard"][];
            setup_projects: components["schemas"]["SetupProject"][];
            setup_runs: components["schemas"]["SetupRunItem"][];
            steps: components["schemas"]["StepItem"][];
            stopped_cards: components["schemas"]["StoppedCard"][];
            stopped_features: components["schemas"]["StoppedFeature"][];
        };
        WhoAmI: {
            /** Format: uuid */
            account_id: string;
        };
        Worker: {
            base_image: string;
            doing?: null | components["schemas"]["WorkerDoing"];
            /** Format: date-time */
            first_seen_at: string;
            /** Format: uuid */
            id: string;
            /** Format: date-time */
            last_seen_at: string;
            machine_name: string;
            name: string;
            rebuild: null | string;
            recipe_version: string;
            run: null | components["schemas"]["WorkerRun"];
            slot_kind: string;
            /** Format: int32 */
            slot_number: number;
        };
        WorkerDoing: {
            doing?: null | string;
            feature?: null | string;
            reason?: null | string;
            /** Format: date-time */
            since?: null | string;
            state: string;
            title?: null | string;
            /** Format: date-time */
            until?: null | string;
            waiting?: null | string;
        };
        WorkerList: {
            budget?: null | components["schemas"]["BudgetHold"];
            cannot_run?: null | string;
            held: null | string;
            on_the_key?: null | components["schemas"]["KeyState"];
            recipe_version: null | string;
            slots: components["schemas"]["SlotStatus"][];
            workers: components["schemas"]["Worker"][];
        };
        WorkerMemoryAnswer: {
            /** Format: int32 */
            worker_memory_gb: number;
        };
        WorkerMemoryRequest: {
            /** Format: double */
            worker_memory_gb: null | number;
        };
        WorkerRun: {
            /** Format: int32 */
            card_number: null | number;
            /** Format: int32 */
            feature_number: null | number;
            kind: string;
        };
        WorkersHealth: {
            cannot_run: null | string;
            /** Format: int32 */
            count: number;
            held: null | string;
            /** Format: int32 */
            online: number;
            /** Format: int32 */
            problems: number;
            working: boolean;
        };
    };
    responses: never;
    parameters: never;
    requestBodies: never;
    headers: never;
    pathItems: never;
}
export type $defs = Record<string, never>;
export interface operations {
    getApiKey: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ApiKeyStatus"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    setApiKey: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ApiKeyRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ApiKeyStatus"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    removeApiKey: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    getAttention: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["Attention"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    answerCard: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["AnswersRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    getClaudeLogin: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ClaudeLoginStatus"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    setClaudeLogin: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ClaudeLoginRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ClaudeLoginStatus"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    removeClaudeLogin: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    getCopy: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["Copy"];
                };
            };
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    closeCopy: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    giveCopyMoreTime: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["Copy"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    answerDecisionIssue: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: {
            content: {
                "application/json": null | components["schemas"]["DecisionIssueAnswer"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    getDisplay: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["DisplayData"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    startGitHubLink: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["LinkStarted"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Forbidden */
            403: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    unlinkGitHub: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Forbidden */
            403: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    listConnectableRepositories: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["Connectable"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    health: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["Health"];
                };
            };
        };
    };
    machineBaseContext: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/gzip": components["schemas"]["Stream"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    machineCopyBuildFailed: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["TrialBuildFailedRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    machineCopyNodeFailed: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CopyNodeFailedRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    machineEnroll: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["EnrollRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["EnrollAnswer"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    machineHello: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["MachineHelloRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["MachineHelloAnswer"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    machineSlotKey: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SlotKeyAnswer"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    machineSlotRecipe: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "text/plain": string;
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    machineSlotTailscale: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["TailscaleKeyAnswer"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    machineSync: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["MachineSyncRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["MachineSyncAnswer"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    machineTrialBuildFailed: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["TrialBuildFailedRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    listMachines: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["Machine"][];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    newMachineEnrollment: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["MachineEnrollment"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    removeMachine: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    saveKeepFree: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["KeepFreeRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["KeepFreeRequest"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    getPaused: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["AllPausedState"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    pauseEverything: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["PauseRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    listProjects: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ProjectList"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    connectRepository: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ConnectRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["Project"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    disconnectProject: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    getBoard: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["Board"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    actOnBoard: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
                action: string;
            };
            cookie?: never;
        };
        requestBody?: {
            content: {
                "application/json": null | components["schemas"]["BoardActionRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    listCards: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CardList"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    getCard: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CardStoryView"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    dropCard: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    mergeCard: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["MergeRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    runCardAgain: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    runCardNow: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    runCardBySchedule: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    getCardScreenshot: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
                name: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "image/png": components["schemas"]["Stream"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Bad Gateway */
            502: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    sendBackCard: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SendBackRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    getFeature: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["FeatureStoryView"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    askForCopy: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["Copy"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    answerDecisionFine: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
                run: string;
                position: number;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["DecisionAnswer"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    sendBackDecision: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
                run: string;
                position: number;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SendBackRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    getFeatureMerge: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["FeatureMergeConfirmation"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    mergeFeature: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["MergeRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    runFeatureAgain: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    runFeatureNow: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    runFeatureBySchedule: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    sendBackFeature: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SendBackRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    pauseProject: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["PauseRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    listPlacements: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["Placement"][];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    savePlacements: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: {
            content: {
                "application/json": null | components["schemas"]["PlacementRequest"][];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["Placement"][];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    refreshProject: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description Accepted */
            202: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    resumeProject: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ResumeRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    saveRunSettings: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["RunSettingsRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ProjectSettings"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    readRunLog: {
        parameters: {
            query?: {
                after?: number;
            };
            header?: never;
            path: {
                id: string;
                run: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["RunLogPage"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    streamRunLog: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                run: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "text/event-stream": components["schemas"]["SseItemOfRunLogLine"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    stopRun: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                run: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description Accepted */
            202: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    getSchedules: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ProjectSchedules"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    replaceSchedules: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ScheduleRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ProjectSchedules"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    getProjectSettings: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ProjectSettings"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    saveProjectSettings: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SettingsRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ProjectSettings"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    getProjectSetup: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ProjectSetup"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    checkProjectAgain: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    getSetupPicture: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                check: string;
                name: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "image/png": components["schemas"]["Stream"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    mergeProjectSetup: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SetupMergeRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    runProjectSetupAgain: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SetupRunAgainRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    sendProjectSetupBack: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SetupSendBackRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    retrySlot: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                slot: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    getStep: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                number: number;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["StepView"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    stopProjectNow: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["StopNowAnswer"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    getProjectValues: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ProjectValueList"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    setProjectValue: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                name: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ProjectValueRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    removeProjectValue: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
                name: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    saveWorkerMemory: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: {
            content: {
                "application/json": null | components["schemas"]["WorkerMemoryRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["WorkerMemoryAnswer"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    listWorkers: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["WorkerList"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    listRunning: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["RunningList"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    streamRunning: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "text/event-stream": components["schemas"]["SseItemOfRunningList"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    status: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["DevFlowStatus"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    getTailscaleKey: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["TailscaleKeyStatus"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    setTailscaleKey: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["TailscaleKeyRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["TailscaleKeyStatus"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    removeTailscaleKey: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    getTimeZone: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["TimeZoneAnswer"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    setTimeZone: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["TimeZoneRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["TimeZoneAnswer"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    getUsage: {
        parameters: {
            query?: {
                period?: string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["UsageView"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    listWaiting: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["WaitingList"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    whoami: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["WhoAmI"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    workerHello: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["HelloRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    workerNextJob: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["NextJobRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["Job"];
                };
            };
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Conflict */
            409: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    workerJobLog: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["LogRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["LogAnswer"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    workerJobProgress: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ProgressRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
        };
    };
    workerPushKey: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["PushKeyRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PushKeyAnswer"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    workerJobResult: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ResultRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["HttpValidationProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    workerRecipe: {
        parameters: {
            query?: {
                commit?: string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "text/plain": string;
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
            /** @description Not Found */
            404: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Unprocessable Entity */
            422: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Service Unavailable */
            503: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
}
