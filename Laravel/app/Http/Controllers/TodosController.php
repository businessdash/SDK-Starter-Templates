<?php

namespace App\Http\Controllers;

use App\Bd\Auth;
use App\Bd\Bd;
use App\Bd\Client;
use Illuminate\Http\RedirectResponse;
use Illuminate\Http\Request;
use Illuminate\View\View;

/**
 * The relational custom-database demo.
 *
 * `bd.data-model.config.ts` declares two objects: `todos`, and `todoImages`
 * whose `todo` field is a RELATION back to todos. Push them with
 * `npm run sync-data-model`, promote in the dashboard, then set the generated
 * "Todo Form" Live.
 *
 * Read path: `dataModel()->listRecords()` — relations come back as links and
 * are joined here, server-side.
 * Write path: `forms()->submit()` against the generated form. That is the
 * documented create path; there is deliberately no direct row-insert API, so
 * validation stays on the platform.
 *
 * Both tables use row-level security (`rlsPolicies` in the config): each
 * signed-in customer reads only their own todos, so reads and the form carry
 * their `bd_session` token. Signed-out visitors are asked to sign in.
 *
 * Reads need `metadata:read_records` on the key.
 */
class TodosController extends Controller
{
    private const TODO_FORM_SLUG = 'todo-form';

    public function index(Request $request): View
    {
        $token = $this->sessionToken($request);
        if ($token === null) {
            return view('pages.todos', [
                'todos' => [],
                'imagesByTodo' => [],
                'configured' => Bd::configured(),
                'signedOut' => true,
            ]);
        }

        $todos = Bd::attempt(
            static fn (Client $c) => $c->dataModel($token)->listAllRecords('todos'),
            default: [],
        );

        $images = Bd::attempt(
            static fn (Client $c) => $c->dataModel($token)->listAllRecords('todoImages'),
            default: [],
        );

        // Join images onto their todo. The relation arrives as a link value,
        // so group by whichever id shape the record carries.
        $imagesByTodo = [];
        foreach ($images as $image) {
            $todoRef = $image['fields']['todo'] ?? null;
            $todoId = is_array($todoRef) ? ($todoRef['id'] ?? null) : $todoRef;
            if (is_string($todoId)) {
                $imagesByTodo[$todoId][] = $image;
            }
        }

        return view('pages.todos', [
            'todos' => $todos,
            'imagesByTodo' => $imagesByTodo,
            'configured' => Bd::configured(),
            'signedOut' => false,
        ]);
    }

    public function store(Request $request): RedirectResponse
    {
        $validated = $request->validate([
            'title' => ['required', 'string', 'max:200'],
            'notes' => ['nullable', 'string', 'max:2000'],
        ]);

        $token = $this->sessionToken($request);
        if ($token === null) {
            return redirect()->route('portal');
        }

        $result = Bd::attempt(static fn (Client $c) => $c->forms()->submit(
            self::TODO_FORM_SLUG,
            array_filter([
                'title' => $validated['title'],
                'notes' => $validated['notes'] ?? null,
                'done' => false,
            ], static fn ($v) => $v !== null),
            source: 'laravel-starter',
            // The signed-in customer owns the new todo (row-level security).
            sessionToken: $token,
        ));

        if ($result) {
            Bd::forget(['bd:data-model']);
        }

        return back()->with(
            'todo_status',
            $result ? 'Added.' : 'Could not add that todo — is the Todo Form set Live?'
        );
    }

    /** The signed-in customer's session token, or null when nobody is signed in. */
    private function sessionToken(Request $request): ?string
    {
        $cookie = $request->cookie(config('bd.session_cookie'));
        if (! is_string($cookie) || $cookie === '') {
            return null;
        }
        $auth = Auth::fromConfig();

        return $auth && $auth->session($cookie) ? $cookie : null;
    }
}
