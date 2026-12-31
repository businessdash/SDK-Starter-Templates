defmodule BdStarterWeb.PlansTest do
  @moduledoc "The plans page, checkout and the paywall, against a stand-in for BD."
  use ExUnit.Case, async: false

  import Phoenix.ConnTest
  import Phoenix.LiveViewTest, only: [rendered_to_string: 1]

  alias BdStarter.{Bd, FakeBd}
  alias BdStarter.Bd.{Paywall, Plans}

  @endpoint BdStarterWeb.Endpoint
  @paywall "customer-portal/paywall"
  @checkout "subscriptions/p2/checkout"
  @secret "thank you for being one"

  setup do
    {bd, host} =
      FakeBd.start(%{
        "subscriptions" => {200, %{"items" => []}},
        @checkout => {200, %{"stripeUrl" => "https://pay.test/1"}},
        @paywall => {200, %{"allowed" => true, "reason" => "plan"}}
      })

    settings = [
      bd_host: host,
      bd_api_key: "bd_test",
      bd_site_id: "site",
      bd_site_origin: "http://localhost"
    ]

    before = for {key, _} <- settings, do: {key, Application.get_env(:bd_starter, key)}
    for {key, value} <- settings, do: Application.put_env(:bd_starter, key, value)

    on_exit(fn ->
      for {key, value} <- before, do: Application.put_env(:bd_starter, key, value)
      Bd.purge(["bd:subscriptions"])
    end)

    {:ok, bd: bd, conn: as("tok")}
  end

  defp as(token), do: build_conn() |> put_req_cookie("bd_session", token)
  defp page(path), do: build_conn() |> get(path) |> html_response(200)

  defp cases do
    [__DIR__, "fixtures", "plans-parity.json"]
    |> Path.join()
    |> File.read!()
    |> Jason.decode!()
    |> Map.fetch!("cases")
  end

  defp publish(bd) do
    items = Enum.at(cases(), 2)["items"]
    FakeBd.answer(bd, "subscriptions", 200, %{"items" => items})
  end

  # This starter's snake_case answer as the SDK's. Bonus months are only offered here.
  defp as_sdk(%{} = map) do
    for {key, value} <- map, key != :bonuses, into: %{} do
      [first | rest] = key |> Atom.to_string() |> String.split("_")
      {Enum.join([first | Enum.map(rest, &String.capitalize/1)]), as_sdk(value)}
    end
  end

  defp as_sdk(list) when is_list(list), do: Enum.map(list, &as_sdk/1)
  defp as_sdk(value), do: value

  test "it shows what the SDK shows" do
    for c <- cases() do
      assert as_sdk(Plans.page(c["items"], c["period"])) == c["page"], c["name"]
    end

    assert Plans.page([], ["year"]).period == "month"
  end

  test "samples until a plan is published", %{bd: bd} do
    html = page("/subscriptions")

    for text <- ["These are sample plans.", "$49.00", "14-day free trial"],
        do: assert(html =~ text)

    assert html =~ "Compare plans"
    refute html =~ "/checkout"

    yearly = page("/subscriptions?billing=year")
    assert yearly =~ "$490.00"
    refute yearly =~ "$49.00"

    # The first real plan shows on the next visit.
    publish(bd)
    html = page("/subscriptions")
    assert html =~ "Crew"
    refute html =~ "sample"
  end

  test "samples without keys", %{bd: bd} do
    Application.put_env(:bd_starter, :bd_api_key, nil)
    assert page("/subscriptions") =~ "These are sample plans."
    assert FakeBd.asked(bd, "subscriptions") == []
  end

  test "a failed call shows an error and no samples", %{bd: bd} do
    for {status, body} <- [{403, %{}}, {400, %{"message" => "no"}}, {200, %{"odd" => true}}] do
      FakeBd.answer(bd, "subscriptions", status, body)
      html = page("/subscriptions")
      assert html =~ "We couldn't load the plans"
      refute html =~ "sample plans"
      refute html =~ "$49.00"
    end
  end

  test "every way to pay", %{bd: bd} do
    publish(bd)
    html = page("/subscriptions")

    for text <- [
          "One &lt;van&gt; &amp; a phone.",
          "Recommended",
          "50% off for 3 months",
          "plus $5.00 per rep, at least 3",
          "Coming soon",
          ~s(value="p2m"),
          "$129.00",
          ~s(value="p2q"),
          "$999.00",
          ~s(value="p2l")
        ],
        do: assert(html =~ text)

    assert page("/subscriptions?billing=year") =~ ~s(value="p2y")
    assert html =~ ~r{<td>\s*<span class="plan-tag">Coming soon</span>\s*</td>}
  end

  test "checkout goes out as the customer", %{conn: conn, bd: bd} do
    form = %{"choice" => "p2y", "billing" => "year", "amountCents" => "1"}
    assert redirected_to(post(conn, "/#{@checkout}", form)) == "https://pay.test/1"
    assert [{_, "tok"}] = FakeBd.asked(bd, @checkout)
    assert [%{"priceId" => "p2y"} = sent] = FakeBd.posted(bd, @checkout)
    assert sent |> Map.keys() |> Enum.sort() == ~w(cancelUrl priceId successUrl)

    assert %URI{host: "localhost", path: "/subscriptions", query: query} =
             URI.parse(sent["cancelUrl"])

    assert URI.decode_query(query) == %{"billing" => "year", "status" => "cancelled"}
  end

  test "checkout signed out, or refused", %{conn: conn, bd: bd} do
    sign_in = "/my-account?next=%2Fsubscriptions%3Fbilling%3Dyear"
    assert redirected_to(post(build_conn(), "/#{@checkout}", %{"billing" => "year"})) == sign_in
    assert FakeBd.asked(bd, @checkout) == []

    FakeBd.answer(bd, @checkout, 401, %{"message" => "x"})
    assert redirected_to(post(conn, "/#{@checkout}", %{"billing" => "year"})) == sign_in

    FakeBd.answer(bd, @checkout, 409, %{"message" => "You already have this plan."})
    conn = post(conn, "/#{@checkout}", %{"choice" => "p2m"})
    assert redirected_to(conn) == "/subscriptions"
    assert Phoenix.Flash.get(conn.assigns.flash, :error) == "You already have this plan."
  end

  test "members, signed out: to sign in and back", %{bd: bd} do
    conn = get(build_conn(), "/members?a=1")
    assert redirected_to(conn) == "/my-account?next=%2Fmembers%3Fa%3D1"
    refute conn.resp_body =~ @secret
    assert FakeBd.asked(bd, @paywall) == []

    FakeBd.answer(bd, @paywall, 401, %{})
    assert redirected_to(get(as("old"), "/members")) == "/my-account?next=%2Fmembers"
  end

  test "members without a plan, who then pays", %{bd: bd} do
    FakeBd.answer(bd, @paywall, 200, %{"allowed" => false, "reason" => "upgrade"})
    conn = get(as("new"), "/members")
    assert redirected_to(conn) == "/subscriptions"
    refute conn.resp_body =~ @secret

    # A no isn't kept, so the next page opens.
    FakeBd.answer(bd, @paywall, 200, %{"allowed" => true, "reason" => "plan"})
    conn = get(as("new"), "/members")
    assert html_response(conn, 200) =~ @secret
    assert Plug.Conn.get_resp_header(conn, "cache-control") == ["no-store, private"]
  end

  test "it stays closed when nobody can say", %{bd: bd} do
    for {status, body} <- [
          {403, %{}},
          {200, %{"allowed" => "yes"}},
          {200, %{"allowed" => 1}},
          {200, %{}},
          {200, %{"available" => false, "reason" => "payment_required", "message" => "x"}}
        ] do
      FakeBd.answer(bd, @paywall, status, body)
      html = as("unsure") |> get("/members") |> html_response(503)
      assert html =~ "check your plan"
      refute html =~ @secret
    end
  end

  test "a yes is kept for that customer and that name", %{bd: bd} do
    assert %Paywall{allowed: true, reason: :plan, href: nil} = Bd.paywall("kept", "pro")
    FakeBd.answer(bd, @paywall, 200, %{"allowed" => false, "reason" => "upgrade"})
    assert Bd.paywall("kept", "pro").allowed
    assert [{"name=pro", "kept"}] = FakeBd.asked(bd, @paywall)

    refute Bd.paywall("someone-else", "pro").allowed
    refute Bd.paywall("kept").allowed
    refute Bd.paywall("kept", "pro", org_id: "org").allowed

    # Asked afresh, the no replaces the kept yes.
    refute Bd.paywall("kept", "pro", fresh: true).allowed
    refute Bd.paywall("kept", "pro").allowed
  end

  test "a kept yes ends after five minutes, and doesn't hold the token" do
    assert Bd.paywall("tok-secret", "timed").allowed
    kept = :ets.tab2list(:bd_paywall)
    refute inspect(kept, limit: :infinity, binaries: :as_strings) =~ "tok-secret"
    left = (kept |> Enum.map(&elem(&1, 2)) |> Enum.max()) - System.monotonic_time(:millisecond)
    assert left in 290_000..300_000
  end

  test "customers asking at the same moment share one call", %{bd: bd} do
    FakeBd.answer(bd, @paywall, 200, %{"allowed" => false})
    asks = for _ <- 1..5, do: Task.async(fn -> Bd.paywall("busy", "slow").reason end)
    assert Task.await_many(asks) == List.duplicate(:upgrade, 5)
    assert length(FakeBd.asked(bd, @paywall)) == 1
  end

  test "sign-in only comes back to this site" do
    for path <- ["//evil.test", "/\\evil.test", "/\t/evil.test", "https://evil.test"],
        do: assert(Bd.paywall(nil, "pro", return_to: path).href == "/my-account")

    assert Bd.paywall(nil, "pro", return_to: "/reports").href == "/my-account?next=%2Freports"
  end

  test "part of a page" do
    part = fn access ->
      assigns = %{access: access}
      import Phoenix.Component, only: [sigil_H: 2]
      import BdStarterWeb.PaywallComponents
      rendered_to_string(~H"<.paywall access={@access}>Secret</.paywall>")
    end

    assert part.(%Paywall{allowed: true, reason: :plan}) =~ "Secret"
    html = part.(%Paywall{allowed: false, reason: :upgrade, href: "/subscriptions"})
    assert html =~ "See plans"
    refute html =~ "Secret"
  end
end
