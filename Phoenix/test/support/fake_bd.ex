defmodule BdStarter.FakeBd do
  @moduledoc """
  A stand-in for BD's API on a free local port, answering each path with what
  a test sets and keeping what it was sent.
  """
  @behaviour Plug
  import Plug.Conn

  def start(answers) do
    {:ok, agent} = Agent.start_link(fn -> %{answers: answers, sent: [], asked: []} end)

    {:ok, server} =
      Bandit.start_link(plug: {__MODULE__, agent}, port: 0, ip: :loopback, startup_log: false)

    {:ok, {_ip, port}} = ThousandIsland.listener_info(server)
    {agent, "http://127.0.0.1:#{port}"}
  end

  def answer(agent, path, status, body),
    do: Agent.update(agent, &put_in(&1, [:answers, path], {status, body}))

  @doc "The JSON bodies posted to `path`, oldest first."
  def posted(agent, path) do
    for {^path, body} <- Agent.get(agent, & &1.sent), do: body
  end

  @doc "The `{query, session token}` of each call to `path`, oldest first."
  def asked(agent, path) do
    for {^path, query, token} <- Agent.get(agent, & &1.asked), do: {query, token}
  end

  @impl true
  def init(agent), do: agent

  @impl true
  def call(conn, agent) do
    path = String.replace_prefix(conn.request_path, "/api/package/v1/", "")
    {:ok, body, conn} = read_body(conn)

    asked =
      {path, conn.query_string, conn |> get_req_header("x-bd-session-token") |> List.first()}

    Agent.update(agent, &Map.update!(&1, :asked, fn a -> a ++ [asked] end))

    if conn.method == "POST" do
      Agent.update(agent, &Map.update!(&1, :sent, fn s -> s ++ [{path, Jason.decode!(body)}] end))
    end

    {status, answer} = Agent.get(agent, &Map.get(&1.answers, path, {404, %{}}))
    # Slow enough for a second caller to arrive while the first waits.
    if conn.query_string =~ "name=slow", do: Process.sleep(150)

    conn
    |> put_resp_content_type("application/json")
    |> send_resp(status, Jason.encode!(answer))
  end
end
