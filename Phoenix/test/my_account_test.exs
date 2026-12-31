defmodule BdStarterWeb.MyAccountTest do
  @moduledoc "/my-account against a stand-in for BD."
  use ExUnit.Case, async: false

  import Phoenix.ConnTest

  alias BdStarter.CustomerAccount
  alias BdStarter.FakeBd

  @endpoint BdStarterWeb.Endpoint
  @job "11111111-2222-4333-8444-555555555555"
  @subscription "customer-portal/subscription"

  setup do
    {bd, host} =
      FakeBd.start(%{
        "auth/me" =>
          {200,
           %{
             "user" => %{"email" => "ada@example.com", "firstName" => "Ada <b>"},
             "organizationId" => "org"
           }},
        @subscription =>
          {200,
           %{
             "subscription" => %{
               "hasAccess" => true,
               "type" => "monthly_subscribed",
               "cancelledButActive" => false,
               "expiresAt" => "2026-09-03T10:00:00Z",
               "plan" => %{"name" => "Gold"}
             }
           }},
        "customer-portal/subscription/cancel" => {200, %{"cancelAtPeriodEnd" => true}},
        "customer-portal/work" =>
          {200,
           %{
             "unlinked" => false,
             "jobs" => [
               %{"id" => @job, "name" => "Roof", "status" => "in_progress"},
               %{
                 "id" => "b",
                 "name" => "Boiler",
                 "status" => "done",
                 "statusCompletedAt" => "2026-08-04T09:00:00Z"
               }
             ]
           }},
        "customer-portal/reviews" => {200, %{"status" => "pending"}}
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
    end)

    {:ok, bd: bd, conn: build_conn() |> put_req_cookie("bd_session", "tok-secret")}
  end

  defp in_order(html, parts) do
    Enum.reduce(parts, html, fn part, rest ->
      assert [_, rest] = String.split(rest, part, parts: 2), "#{part} is missing or out of order"
      rest
    end)
  end

  test "the dashboard", %{conn: conn} do
    conn = get(conn, "/my-account")
    html = html_response(conn, 200)

    in_order(html, [
      "Welcome back, Ada",
      "Sign out",
      "Your plan",
      "Gold",
      "Renews Sep 3, 2026.",
      "Cancel plan",
      "Current jobs",
      "Roof",
      "Leave a review",
      @job,
      "Past jobs",
      "Boiler",
      "Completed Aug 4, 2026",
      "Members page",
      "Delete my account"
    ])

    refute html =~ "Ada <b>"
    refute html =~ "tok-secret"
    assert [cache] = Plug.Conn.get_resp_header(conn, "cache-control")
    assert cache =~ "no-store"
  end

  test "cancelling and keeping the plan", %{conn: conn, bd: bd} do
    assert redirected_to(post(conn, "/my-account/plan", %{"intent" => "cancel"})) ==
             "/my-account?plan=cancelled"

    html = conn |> get("/my-account?plan=cancelled") |> html_response(200)
    assert html =~ "Keep my plan"
    refute html =~ "Cancel plan"

    assert redirected_to(post(conn, "/my-account/plan", %{"intent" => "resume"})) ==
             "/my-account?plan=resumed"

    assert FakeBd.posted(bd, "customer-portal/subscription/cancel") ==
             [%{"resume" => false}, %{"resume" => true}]
  end

  test "a change that fails says so", %{conn: conn, bd: bd} do
    FakeBd.answer(bd, "customer-portal/subscription/cancel", 409, %{})

    for intent <- ["cancel", "other"] do
      assert redirected_to(post(conn, "/my-account/plan", %{"intent" => intent})) ==
               "/my-account?plan=error"
    end

    html = conn |> get("/my-account?plan=error") |> html_response(200)
    in_order(html, ["Cancel plan", "We couldn't change your plan. Please try again."])
  end

  test "an unreadable part leaves the rest", %{conn: conn, bd: bd} do
    FakeBd.answer(bd, @subscription, 403, %{})
    FakeBd.answer(bd, "customer-portal/work", 403, %{})
    html = conn |> get("/my-account") |> html_response(200)

    assert html =~ "We couldn't load your jobs just now."
    refute html =~ "Your plan"
    refute html =~ "You don't have a plan yet."
    refute html =~ "You don't have any jobs yet."
  end

  test "without a plan, the section needs one on sale", %{conn: conn, bd: bd} do
    FakeBd.answer(bd, @subscription, 200, %{
      "subscription" => nil,
      "offerings" => [%{"id" => "p"}]
    })

    html = conn |> get("/my-account") |> html_response(200)
    in_order(html, ["Your plan", "You don't have a plan yet.", ~s(href="/subscriptions")])

    FakeBd.answer(bd, @subscription, 200, %{"subscription" => nil, "offerings" => []})
    html = conn |> get("/my-account") |> html_response(200)
    refute html =~ "Your plan"
    refute html =~ "See plans"
    assert html =~ "Current jobs"

    FakeBd.answer(bd, @subscription, 403, %{})
    html = conn |> get("/my-account?plan=error") |> html_response(200)
    assert html =~ "We couldn't change your plan. Please try again."
    refute html =~ "You don't have a plan yet."
  end

  test "no jobs, and no linked account", %{conn: conn, bd: bd} do
    FakeBd.answer(bd, "customer-portal/work", 200, %{"unlinked" => false, "jobs" => []})
    assert conn |> get("/my-account") |> html_response(200) =~ "You don't have any jobs yet."
    FakeBd.answer(bd, "customer-portal/work", 200, %{"unlinked" => true, "jobs" => []})

    assert conn |> get("/my-account") |> html_response(200) =~
             "We couldn't find any jobs linked to your account yet."
  end

  test "a job review names the job", %{conn: conn, bd: bd} do
    review = %{"rating" => "4", "title" => "Tidy", "body" => "Good work", "jobId" => @job}
    conn = post(conn, "/my-account/review", review)
    assert redirected_to(conn) == "/my-account"
    assert Phoenix.Flash.get(conn.assigns.flash, :info) == CustomerAccount.review_sent()
    assert FakeBd.posted(bd, "customer-portal/reviews") == [%{review | "rating" => 4}]
  end

  test "a review that fails keeps what was written", %{conn: conn, bd: bd} do
    FakeBd.answer(bd, "customer-portal/reviews", 400, %{})
    review = %{"rating" => "2", "body" => "Kept words", "jobId" => @job}
    html = conn |> post("/my-account/review", review) |> html_response(422)
    in_order(html, ["<details open", "submit your review. Please try again.", "Kept words"])
    refute html =~ "Thanks!"
  end

  test "signed out, nothing is changed", %{conn: conn, bd: bd} do
    FakeBd.answer(bd, "auth/me", 401, %{})
    assert redirected_to(post(conn, "/my-account/plan", %{"intent" => "cancel"})) == "/my-account"

    assert redirected_to(post(conn, "/my-account/review", %{"rating" => "5", "body" => "x"})) ==
             "/my-account"

    assert FakeBd.posted(bd, "customer-portal/subscription/cancel") == []
    assert FakeBd.posted(bd, "customer-portal/reviews") == []
  end
end
