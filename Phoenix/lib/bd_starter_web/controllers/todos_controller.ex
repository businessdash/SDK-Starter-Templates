defmodule BdStarterWeb.TodosController do
  use BdStarterWeb, :controller

  alias BdStarter.Bd
  alias BdStarter.Bd.Auth

  @form_slug "todo-form"

  @doc """
  The relational custom-database demo.

  Read path: `dataModel.listRecords` — relations come back as links, joined
  here server-side. Write path: `forms.submit` against the generated form,
  which is the documented create path (there is no direct row-insert API, so
  validation stays on the platform).

  Both tables use row-level security: each signed-in customer reads only their
  own todos (reads and the form carry their `bd_session` token). Signed-out
  visitors are asked to sign in.
  """
  def index(conn, _params) do
    case session_token(conn) do
      nil ->
        render(conn, :index,
          todos: [],
          images_by_todo: %{},
          configured: Bd.configured?(),
          signed_out: true
        )

      token ->
        index_signed_in(conn, token)
    end
  end

  defp index_signed_in(conn, token) do
    todos = Bd.todos(token)

    images_by_todo =
      Bd.todo_images(token)
      |> Enum.group_by(fn image ->
        case get_in(image, ["fields", "todo"]) do
          %{"id" => id} -> id
          id when is_binary(id) -> id
          _ -> nil
        end
      end)

    render(conn, :index,
      todos: todos,
      images_by_todo: images_by_todo,
      configured: Bd.configured?(),
      signed_out: false
    )
  end

  def create(conn, params) do
    title = params |> Map.get("title", "") |> String.trim()
    token = session_token(conn)

    cond do
      token == nil ->
        redirect(conn, to: ~p"/my-account")

      title == "" ->
        conn |> put_flash(:error, "A title is required.") |> redirect(to: ~p"/todos")

      true ->
        add(conn, token, title, params)
    end
  end

  defp add(conn, token, title, params) do
    data = %{"title" => title, "done" => false}
    data = if params["notes"], do: Map.put(data, "notes", params["notes"]), else: data

    # The signed-in customer owns the new todo (row-level security).
    case Bd.form_submit(@form_slug, data, source: "phoenix-starter", session_token: token) do
      nil ->
        conn
        |> put_flash(:error, ~s(Could not add that todo — is the "Todo Form" set Live?))
        |> redirect(to: ~p"/todos")

      _ ->
        conn |> put_flash(:info, "Added.") |> redirect(to: ~p"/todos")
    end
  end

  # The signed-in customer's `bd_session` token, or nil when nobody is.
  defp session_token(conn) do
    conn = fetch_cookies(conn)

    case conn.cookies[Application.get_env(:bd_starter, :bd_session_cookie, "bd_session")] do
      value when is_binary(value) and value != "" ->
        if Auth.session(Bd.client(), value) != nil, do: value, else: nil

      _ ->
        nil
    end
  end
end
