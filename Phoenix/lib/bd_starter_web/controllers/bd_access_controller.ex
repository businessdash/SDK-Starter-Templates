defmodule BdStarterWeb.BdAccessController do
  @moduledoc """
  Two more of the JS SDK's `createAuthHandler` routes, in Elixir, so its
  `createBetaSignup` and `<bd-logo>` work on this site's pages:

      GET  /api/bd-auth/access/:program   a beta or waitlist, and where the customer stands
      POST /api/bd-auth/access/:program   %{role?, note?} → applies for the signed-in customer
      GET  /api/bd-auth/branding          the business's logos

  POSTs must be JSON (a cross-site form can't send that without a CORS
  preflight), which is why they skip the :browser pipeline's CSRF check.
  """
  use BdStarterWeb, :controller

  alias BdStarter.Bd
  alias BdStarter.Bd.Access

  def show(conn, %{"program" => key}),
    do: answer(conn, Access.program(Bd.client(), key, session(conn)))

  def apply(conn, %{"program" => key}) do
    cond do
      not json?(conn) ->
        answer(conn, {:refused, 415, "unsupported_media_type", "Send JSON."})

      # Plug.Parsers puts a top-level JSON array under "_json".
      Map.has_key?(conn.body_params, "_json") ->
        answer(conn, {:refused, 400, "invalid_json", "Check the form and try again."})

      true ->
        answer(conn, Access.apply_for(Bd.client(), key, session(conn), conn.body_params))
    end
  end

  def branding(conn, _params) do
    case Bd.branding() do
      branding when map_size(branding) > 0 ->
        conn |> put_resp_header("cache-control", "private, max-age=60") |> json(branding)

      _ ->
        answer(conn, {:refused, 503, "unavailable", Access.unavailable()})
    end
  end

  defp session(conn) do
    name = Application.get_env(:bd_starter, :bd_session_cookie, "bd_session")
    fetch_cookies(conn).req_cookies[name]
  end

  defp json?(conn) do
    conn
    |> get_req_header("content-type")
    |> Enum.any?(&String.starts_with?(String.downcase(&1), "application/json"))
  end

  defp answer(conn, {:answered, body}), do: send_json(conn, 200, body)

  defp answer(conn, {:refused, status, code, message}),
    do: send_json(conn, status, %{error: code, message: message})

  defp send_json(conn, status, body) do
    conn
    |> put_resp_header("cache-control", "no-store")
    |> put_status(status)
    |> json(body)
  end
end
