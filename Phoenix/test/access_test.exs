defmodule BdStarter.AccessTest do
  # Beta sign-up and the business's logo, through this site's own routes and a
  # stand-in for BD that answers over HTTP.
  use ExUnit.Case, async: false

  import Phoenix.LiveViewTest, only: [rendered_to_string: 1]
  import Phoenix.Component, only: [sigil_H: 2]
  import BdStarterWeb.BrandComponents

  @program %{
    "key" => "my-beta",
    "kind" => "beta",
    "name" => "My beta",
    "isOpen" => true,
    "roles" => [%{"key" => "tester", "label" => "Tester"}]
  }

  defmodule Stand do
    import Plug.Conn
    def init(opts), do: opts

    def call(conn, test: test) do
      {:ok, body, conn} = read_body(conn)
      session = conn |> get_req_header("x-bd-session") |> List.first()
      send(test, {:asked, conn.method, conn.request_path, session, body})
      {status, answer} = Agent.get(BdStarter.AccessTest.Answers, & &1).(session)

      conn
      |> put_resp_content_type("application/json")
      |> send_resp(status, Jason.encode!(answer))
    end
  end

  setup do
    before = Application.get_all_env(:bd_starter)

    start_supervised!(%{
      id: :answers,
      start: {Agent, :start_link, [fn -> fn _ -> {200, %{}} end end, [name: __MODULE__.Answers]]}
    })

    server = start_supervised!({Bandit, plug: {Stand, test: self()}, port: 0, startup_log: false})
    {:ok, {_, port}} = ThousandIsland.listener_info(server)

    Application.put_all_env(
      bd_starter: [
        bd_host: "http://localhost:#{port}",
        bd_api_key: "bd_test",
        bd_site_id: "site-1"
      ]
    )

    BdStarter.Bd.purge(["bd:marketing"])
    on_exit(fn -> Application.put_all_env(bd_starter: before) end)
    :ok
  end

  defp answers(fun), do: Agent.update(__MODULE__.Answers, fn _ -> fun end)

  defp ask(method, path, body \\ nil, headers \\ []) do
    conn = Plug.Test.conn(method, path, body)
    conn = Enum.reduce(headers, conn, fn {k, v}, conn -> Plug.Conn.put_req_header(conn, k, v) end)
    conn = BdStarterWeb.Endpoint.call(conn, [])
    {conn.status, Jason.decode!(conn.resp_body)}
  end

  @json {"content-type", "application/json"}

  test "reads a program signed out" do
    answers(fn _ -> {200, %{"program" => @program, "standing" => nil}} end)

    assert {200, %{"program" => %{"name" => "My beta"}}} =
             ask(:get, "/api/bd-auth/access/my-beta")

    assert_received {:asked, "GET", "/api/package/v1/auth/access/my-beta", nil, _}
  end

  test "an expired session reads as signed out" do
    answers(fn
      nil -> {200, %{"program" => @program, "standing" => nil}}
      _ -> {401, %{"error" => "session_token_invalid", "message" => "Expired."}}
    end)

    assert {200, %{"standing" => nil}} =
             ask(:get, "/api/bd-auth/access/my-beta", nil, [{"cookie", "bd_session=old"}])
  end

  test "applies with the customer's session" do
    answers(fn _ -> {200, %{"program" => @program, "standing" => %{"status" => "pending"}}} end)
    body = Jason.encode!(%{role: "tester", note: "Hello", other: "x"})

    assert {200, %{"standing" => %{"status" => "pending"}}} =
             ask(:post, "/api/bd-auth/access/my-beta", body, [@json, {"cookie", "bd_session=tok"}])

    assert_received {:asked, "POST", _, "tok", sent}
    assert Jason.decode!(sent) == %{"role" => "tester", "note" => "Hello"}
  end

  test "applying needs a session and JSON" do
    assert {401, %{"error" => "session_required"}} =
             ask(:post, "/api/bd-auth/access/my-beta", "{}", [@json])

    assert {415, _} =
             ask(:post, "/api/bd-auth/access/my-beta", "role=tester", [
               {"content-type", "application/x-www-form-urlencoded"}
             ])

    refute_received {:asked, _, _, _, _}
  end

  test "passes on what BD refuses" do
    answers(fn _ -> {404, %{"error" => "not_found", "message" => "No program."}} end)

    assert {404, %{"error" => "not_found", "message" => "No program."}} =
             ask(:get, "/api/bd-auth/access/x")
  end

  test "the logo is the business's own, or what's inside" do
    answers(fn _ ->
      {200,
       %{
         "orgName" => "Acme & Sons",
         "companyLogoUrl" => "http://f.test/plain.png",
         "logoUrl" => "https://f.test/a.png"
       }}
    end)

    assigns = %{}
    drawn = rendered_to_string(~H"<.bd_logo>Your Business</.bd_logo>")
    assert drawn =~ ~s(src="https://f.test/a.png")
    assert drawn =~ "Acme &amp; Sons"
    refute drawn =~ "Your Business"
    assert {200, %{"orgName" => "Acme & Sons"}} = ask(:get, "/api/bd-auth/branding")

    assert rendered_to_string(~H"<.bd_logo branding={%{}}>Your Business</.bd_logo>") =~
             "Your Business"
  end
end
