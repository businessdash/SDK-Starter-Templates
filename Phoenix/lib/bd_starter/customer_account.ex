defmodule BdStarter.CustomerAccount do
  @moduledoc """
  What /my-account says about a customer's plan and jobs, worked out from BD's
  answers (`Portal.subscription`, `Portal.work`). Plain functions, tested in
  `test/customer_account_test.exs`.
  """

  alias BdStarter.Reviews

  def review_sent, do: "Thanks! Your review was submitted and will appear once it's approved."
  def review_failed, do: "We couldn't submit your review. Please try again."

  @doc """
  The "Your plan" section, or nil when it has nothing to say: no plan and
  nothing on sale, or an answer that couldn't be read. A change that just
  failed (`result` "error") always shows.

  `none` is true only when BD said there's no plan, `offers` when there's one
  to buy.
  """
  def plan_section(response, result \\ nil) do
    plan = plan(response, result)
    offers = is_map(response) and match?([_ | _], response["offerings"])
    failed = result == "error"

    if plan || offers || failed do
      %{plan: plan, none: is_map(response) and is_nil(plan), offers: offers, failed: failed}
    end
  end

  @doc """
  The customer's plan, or nil when they have none (or it couldn't be read).

  `hasAccess` decides, never `status`: a lifetime plan has no period to end,
  and a cancelled one runs until the paid period does. `result` is what the
  last change did ("cancelled" | "resumed"); it wins over the stored answer,
  which lags until the payment provider confirms.
  """
  def plan(response, result \\ nil)

  def plan(%{"subscription" => %{"hasAccess" => true} = plan}, result) do
    name =
      case plan["plan"] do
        %{"name" => name} -> text(name) || "Subscription"
        _ -> "Subscription"
      end

    until = date(plan["expiresAt"])

    cond do
      plan["type"] == "lifetime" ->
        %{
          name: name,
          badge: "Active",
          active: true,
          text: "Yours for good. Nothing renews.",
          intent: nil,
          button: nil
        }

      ending?(plan, result) ->
        %{
          name: name,
          badge: "Cancelled",
          active: false,
          text: "It won't renew. You keep everything#{until && " until #{until}"}.",
          intent: "resume",
          button: "Keep my plan"
        }

      true ->
        %{
          name: name,
          badge: "Active",
          active: true,
          text: if(until, do: "Renews #{until}.", else: "Renews automatically."),
          intent: "cancel",
          button: "Cancel plan"
        }
    end
  end

  def plan(_, _), do: nil

  defp ending?(_plan, "cancelled"), do: true
  defp ending?(_plan, "resumed"), do: false
  defp ending?(plan, _), do: plan["cancelledButActive"] == true

  @doc """
  The customer's jobs, current ones apart from finished ones. Nil when they
  couldn't be loaded, which isn't the same as having none.
  """
  def work(nil), do: nil

  def work(work) do
    jobs = if is_list(work["jobs"]), do: Enum.filter(work["jobs"], &is_map/1), else: []
    {past, current} = jobs |> Enum.map(&job/1) |> Enum.split_with(& &1.completed)
    %{unlinked: work["unlinked"] == true, current: current, past: past}
  end

  defp job(job) do
    completed = text(job["statusCompletedAt"]) != nil
    done = date(job["statusCompletedAt"])
    started = date(job["startDate"])
    due = date(job["dueDate"])

    line = [
      status(job["status"]),
      cond do
        done -> "Completed #{done}"
        started -> "Started #{started}"
        true -> nil
      end,
      if(due && not completed, do: "Due #{due}")
    ]

    %{
      id: to_string(job["id"]),
      name: text(job["name"]) || "Service job",
      completed: completed,
      badge: if(completed, do: "Completed", else: "In progress"),
      line: line |> Enum.reject(&(&1 in [nil, ""])) |> Enum.join(" · ")
    }
  end

  @doc ~s("in_progress" reads "In Progress".)
  def status(status) when is_binary(status) do
    status
    |> String.split(~r/[_\-\s]+/, trim: true)
    |> Enum.map_join(" ", fn word ->
      {first, rest} = String.split_at(word, 1)
      String.upcase(first) <> rest
    end)
  end

  def status(_), do: ""

  @doc ~s("Sep 3, 2026" for a date or a time, or nil for neither.)
  def date(iso) when is_binary(iso) do
    with {:error, _} <- Date.from_iso8601(iso), "" <- Reviews.date(iso) do
      nil
    else
      {:ok, date} -> Calendar.strftime(date, "%b %-d, %Y")
      written -> written
    end
  end

  def date(_), do: nil

  @doc """
  A review from the account page, checked: `Reviews.check/1`, and the job it's
  about when it's about one.
  """
  def review(params) do
    rating =
      case Integer.parse(to_string(params["rating"])) do
        {n, ""} -> n
        _ -> nil
      end

    with {:ok, review} <- Reviews.check(Map.put(params, "rating", rating)) do
      case text(params["jobId"]) do
        nil ->
          {:ok, review}

        id ->
          case Ecto.UUID.cast(id) do
            {:ok, id} -> {:ok, Map.put(review, :jobId, id)}
            :error -> {:error, "We couldn't find that job. Reload the page and try again."}
          end
      end
    end
  end

  defp text(value) when is_binary(value) do
    case String.trim(value) do
      "" -> nil
      text -> text
    end
  end

  defp text(_), do: nil
end
