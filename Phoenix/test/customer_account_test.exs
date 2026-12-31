defmodule BdStarter.CustomerAccountTest do
  @moduledoc "What /my-account says, the same as the other BD starters."
  use ExUnit.Case, async: true

  alias BdStarter.CustomerAccount

  @job "11111111-2222-4333-8444-555555555555"

  defp plan(over \\ %{}, result \\ nil) do
    subscription =
      Map.merge(
        %{
          "hasAccess" => true,
          "status" => "active",
          "type" => "monthly_subscribed",
          "cancelledButActive" => false,
          "expiresAt" => "2026-09-03T10:00:00.000Z",
          "plan" => %{"name" => "Gold"}
        },
        over
      )

    CustomerAccount.plan(%{"subscription" => subscription}, result)
  end

  test "an active plan says when it renews" do
    assert %{name: "Gold", badge: "Active", text: "Renews Sep 3, 2026.", intent: "cancel"} =
             plan()

    assert plan(%{"expiresAt" => nil}).text == "Renews automatically."
    assert plan(%{"plan" => nil}).name == "Subscription"
  end

  test "a cancelled plan runs to its date and can be kept" do
    kept = plan(%{"status" => "cancelled", "cancelledButActive" => true})
    assert kept.text == "It won't renew. You keep everything until Sep 3, 2026."
    assert {kept.badge, kept.intent, kept.button} == {"Cancelled", "resume", "Keep my plan"}

    assert plan(%{"cancelledButActive" => true, "expiresAt" => nil}).text ==
             "It won't renew. You keep everything."
  end

  test "the last change wins over the stored answer" do
    assert plan(%{}, "cancelled").intent == "resume"
    assert plan(%{"cancelledButActive" => true}, "resumed").intent == "cancel"
    assert plan(%{}, "error").intent == "cancel"
  end

  test "a lifetime plan has nothing to cancel, and access decides" do
    assert %{text: "Yours for good. Nothing renews.", intent: nil} = plan(%{"type" => "lifetime"})
    assert plan(%{"hasAccess" => false}) == nil
    assert CustomerAccount.plan(%{"subscription" => nil}) == nil
    assert CustomerAccount.plan(nil) == nil
  end

  test "the plan section shows only with something to say" do
    assert CustomerAccount.plan_section(%{"subscription" => nil, "offerings" => [%{"id" => "p"}]}) ==
             %{plan: nil, none: true, offers: true, failed: false}

    assert CustomerAccount.plan_section(%{"subscription" => nil, "offerings" => []}) == nil
    assert CustomerAccount.plan_section(nil) == nil

    held = %{"subscription" => %{"hasAccess" => true}, "offerings" => []}
    assert CustomerAccount.plan_section(held).plan.name == "Subscription"

    # The change failed and the plan couldn't be read either: no claim about it.
    assert CustomerAccount.plan_section(nil, "error") ==
             %{plan: nil, none: false, offers: false, failed: true}
  end

  test "jobs are current until completed" do
    work =
      CustomerAccount.work(%{
        "unlinked" => false,
        "jobs" => [
          %{
            "id" => "a",
            "name" => " ",
            "status" => "in_progress",
            "startDate" => "2026-09-03",
            "dueDate" => "2026-09-10T00:00:00Z",
            "statusCompletedAt" => nil
          },
          %{
            "id" => "b",
            "name" => "Boiler",
            "status" => "done",
            "startDate" => "2026-08-01",
            "dueDate" => "2026-08-02",
            "statusCompletedAt" => "2026-08-04T09:00:00Z"
          }
        ]
      })

    assert [%{name: "Service job", badge: "In progress", line: line}] = work.current
    assert line == "In Progress · Started Sep 3, 2026 · Due Sep 10, 2026"

    assert [%{name: "Boiler", badge: "Completed", line: "Done · Completed Aug 4, 2026"}] =
             work.past

    assert CustomerAccount.work(nil) == nil
    assert CustomerAccount.work(%{"unlinked" => true}).unlinked
  end

  test "a review carries its job" do
    assert {:ok, %{rating: 4, body: "Good", jobId: @job}} =
             CustomerAccount.review(%{"rating" => "4", "body" => " Good ", "jobId" => @job})

    assert {:ok, review} = CustomerAccount.review(%{"rating" => "5", "body" => "Good"})
    refute Map.has_key?(review, :jobId)

    assert {:error, _} =
             CustomerAccount.review(%{"rating" => "5", "body" => "x", "jobId" => "../x"})

    assert {:error, _} = CustomerAccount.review(%{"rating" => "9", "body" => "x"})
  end
end
