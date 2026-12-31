defmodule BdStarterWeb.PortalHTML do
  @moduledoc false
  use BdStarterWeb, :html

  embed_templates "portal_html/*"

  attr :plan, :map, required: true

  @doc "The plan the customer holds, with Cancel or Keep."
  def plan(assigns) do
    ~H"""
    <div class="account-head">
      <h3>{@plan.name}</h3>
      <span class={["account-badge", @plan.active && "account-badge-on"]}>{@plan.badge}</span>
    </div>
    <p class="muted">{@plan.text}</p>
    <form :if={@plan.intent} method="post" action={~p"/my-account/plan"}>
      <input type="hidden" name="_csrf_token" value={get_csrf_token()} />
      <input type="hidden" name="intent" value={@plan.intent} />
      <button type="submit">{@plan.button}</button>
    </form>
    """
  end

  attr :job, :map, required: true
  attr :draft, :map, default: nil

  @doc "One of the customer's jobs, with a review of it."
  def job_card(assigns) do
    ~H"""
    <li class="card">
      <div class="account-head">
        <div>
          <h3>{@job.name}</h3>
          <p class="muted">{@job.line}</p>
        </div>
        <span class={["account-badge", not @job.completed && "account-badge-on"]}>{@job.badge}</span>
      </div>
      <details open={not is_nil(@draft) and @draft.job_id == @job.id}>
        <summary>★ Leave a review</summary>
        <.review_form job_id={@job.id} draft={@draft} />
      </details>
    </li>
    """
  end

  attr :job_id, :string, default: ""
  attr :draft, :map, default: nil

  @doc """
  A review of the business, or of one job with `job_id`. One that was refused
  comes back in `draft`, with what was written.
  """
  def review_form(assigns) do
    draft = if assigns.draft && assigns.draft.job_id == assigns.job_id, do: assigns.draft

    assigns =
      assign(assigns,
        draft: draft,
        rating: (draft && draft.rating) || "5",
        field: "review-" <> if(assigns.job_id == "", do: "business", else: assigns.job_id)
      )

    ~H"""
    <form method="post" action={~p"/my-account/review"} class="review-form">
      <input type="hidden" name="_csrf_token" value={get_csrf_token()} />
      <p :if={@draft} class="notice notice-error" role="alert">{@draft.error}</p>
      <input :if={@job_id != ""} type="hidden" name="jobId" value={@job_id} />
      <label for={"#{@field}-rating"}>Rating</label>
      <select id={"#{@field}-rating"} name="rating">
        <option :for={n <- 5..1//-1} value={n} selected={@rating == to_string(n)}>
          {String.duplicate("★", n)} ({n})
        </option>
      </select>
      <label for={"#{@field}-title"}>Title (optional)</label>
      <input
        id={"#{@field}-title"}
        name="title"
        maxlength="200"
        placeholder="Great service"
        value={@draft && @draft.title}
      />
      <label for={"#{@field}-body"}>Your review</label>
      <textarea
        id={"#{@field}-body"}
        name="body"
        required
        maxlength="5000"
        placeholder="Tell us how it went…"
      >{@draft && @draft.body}</textarea>
      <button type="submit">Submit review</button>
    </form>
    """
  end
end
