(() => {
  "use strict";

  const state = {
    snapshot: null,
    mode: "day",
    range: "7",
    periods: [],
    pricing: [],
    pricingCheckedAt: null,
    pricingHistoryUpdatedAt: null,
    selectedKey: null,
    selectedDate: null,
    dialogReturnFocus: null
  };

  const rangeOptions = {
    day: [["7", "近 7 天"], ["30", "近 30 天"], ["90", "近 90 天"]],
    week: [["4", "近 4 周"], ["12", "近 12 周"], ["26", "近 26 周"]],
    month: [["3", "近 3 月"], ["6", "近 6 月"], ["12", "近 12 月"]]
  };

  const $ = (id) => document.getElementById(id);
  const elements = {
    dataStatus: $("dataStatus"), pricingStatus: $("pricingStatus"), currentMode: $("currentMode"), currentModel: $("currentModel"),
    modeChangedAt: $("modeChangedAt"), effectiveAt: $("effectiveAt"), totalTokens: $("totalTokens"),
    requestCount: $("requestCount"), totalCost: $("totalCost"), standardTokens: $("standardTokens"),
    standardCost: $("standardCost"), fastTokens: $("fastTokens"), fastCost: $("fastCost"),
    periodCount: $("periodCount"), trendChart: $("trendChart"), emptyChart: $("emptyChart"),
    selectedPeriodLabel: $("selectedPeriodLabel"), selectedPeriodMetrics: $("selectedPeriodMetrics"),
    shareSubtitle: $("shareSubtitle"), standardSharePercent: $("standardSharePercent"),
    fastSharePercent: $("fastSharePercent"), standardShareBar: $("standardShareBar"), fastShareBar: $("fastShareBar"),
    standardShareTokens: $("standardShareTokens"), fastShareTokens: $("fastShareTokens"),
    standardShareCost: $("standardShareCost"), fastShareCost: $("fastShareCost"),
    selectedTotalCost: $("selectedTotalCost"), detailTitle: $("detailTitle"), detailSubtitle: $("detailSubtitle"),
    selectedCost: $("selectedCost"), detailBody: $("detailBody"), segmentDialog: $("segmentDialog"),
    segmentTitle: $("segmentTitle"), segmentSubtitle: $("segmentSubtitle"), segmentCost: $("segmentCost"),
    segmentBody: $("segmentBody"), closeSegmentButton: $("closeSegmentButton"), diagnostics: $("diagnostics"),
    footerStatus: $("footerStatus"), refreshButton: $("refreshButton"), exportButton: $("exportButton"),
    openSessionsButton: $("openSessionsButton"), rangeSelect: $("rangeSelect"), scopeTitle: $("scopeTitle"),
    scopeDescription: $("scopeDescription"), pricingButton: $("pricingButton"), pricingDialog: $("pricingDialog"),
    pricingBody: $("pricingBody"), pricingSubtitle: $("pricingSubtitle"),
    pricingRefreshButton: $("pricingRefreshButton"), closePricingButton: $("closePricingButton"), toast: $("toast"),
    unknownCostButton: $("unknownCostButton"), unknownCostPopover: $("unknownCostPopover"), costCaption: $("costCaption")
  };

  const emptyUsage = () => ({ input: 0, cached: 0, cacheWrite: 0, output: 0, reasoning: 0, total: 0 });
  const emptyCost = () => ({ knownAmount: 0, complete: true, unknownModels: [] });
  const emptyTier = () => ({ usage: emptyUsage(), cost: emptyCost() });

  function addUsage(target, source) {
    Object.keys(target).forEach((key) => { target[key] += Number(source?.[key] || 0); });
  }

  function addCost(target, source) {
    target.knownAmount += Number(source?.knownAmount || 0);
    target.complete = target.complete && Boolean(source?.complete);
    target.unknownModels = [...new Set([...target.unknownModels, ...(source?.unknownModels || [])])];
  }

  function formatToken(value) {
    const number = Number(value || 0);
    if (number >= 1e9) return `${(number / 1e9).toFixed(2)}B`;
    if (number >= 1e6) return `${(number / 1e6).toFixed(2)}M`;
    if (number >= 1e3) return `${(number / 1e3).toFixed(1)}K`;
    return number.toLocaleString("zh-CN");
  }

  function exactToken(value) {
    return Number(value || 0).toLocaleString("zh-CN");
  }

  function formatCost(cost) {
    if (!cost) return "$0.00";
    const suffix = cost.complete ? "" : "+";
    if (!cost.complete && Number(cost.knownAmount || 0) <= 0) return "--";
    return `$${Number(cost.knownAmount || 0).toFixed(2)}${suffix}`;
  }

  function exactCost(cost) {
    if (!cost) return "$0.000000";
    return `$${Number(cost.knownAmount || 0).toFixed(6)}${cost.complete ? "" : "+"}`;
  }

  function costExplanation(cost) {
    if (!cost || cost.complete) return `精确费用 ${exactCost(cost)}`;
    const models = (cost.unknownModels || []).join(" / ");
    const reason = models ? `未计价模型：${models}` : "价格信息不完整（例如 Cache write 单价缺失）";
    return `已知费用 ${exactCost(cost)}；${reason}；实际费用不低于当前金额`;
  }

  function formatHitRate(usage) {
    const input = Number(usage?.input || 0);
    if (input <= 0) return "--";
    return `${(Number(usage?.cached || 0) / input * 100).toFixed(1)}%`;
  }

  function formatDateTime(value) {
    if (!value) return "--";
    const date = new Date(value);
    return new Intl.DateTimeFormat("zh-CN", {
      month: "2-digit", day: "2-digit", hour: "2-digit", minute: "2-digit", second: "2-digit", hour12: false
    }).format(date);
  }

  function formatTime(value) {
    if (!value) return "--";
    return new Intl.DateTimeFormat("zh-CN", {
      hour: "2-digit", minute: "2-digit", second: "2-digit", hour12: false
    }).format(new Date(value));
  }

  function escapeHtml(value) {
    return String(value ?? "").replace(/[&<>'"]/g, (char) => ({
      "&": "&amp;", "<": "&lt;", ">": "&gt;", "'": "&#39;", '"': "&quot;"
    })[char]);
  }

  function rangeDays(days) {
    const bounds = scopeBounds();
    return days.filter((day) => {
      return day.date >= bounds.start && day.date <= bounds.end;
    });
  }

  function renderRangeOptions(reset = false) {
    const options = rangeOptions[state.mode];
    if (reset || !options.some(([value]) => value === state.range)) state.range = options[0][0];
    elements.rangeSelect.innerHTML = options.map(([value, label]) =>
      `<option value="${value}" ${value === state.range ? "selected" : ""}>${label}</option>`).join("");
  }

  function updateScopeDescription() {
    const rangeLabel = elements.rangeSelect.selectedOptions[0]?.textContent?.trim() || "当前范围";
    const modeLabel = { day: "日", week: "周", month: "月" }[state.mode];
    elements.scopeTitle.textContent = `${rangeLabel}统计`;
    elements.scopeDescription.textContent = `总 Token、费用、图表和每日明细同步更新 · 图表按${modeLabel}分组`;
  }

  function scopeBounds() {
    const today = new Date();
    today.setHours(0, 0, 0, 0);
    const count = Number(state.range);
    const start = new Date(today);
    if (state.mode === "week") {
      const day = start.getDay() || 7;
      start.setDate(start.getDate() - day + 1 - (count - 1) * 7);
    } else if (state.mode === "month") {
      start.setDate(1);
      start.setMonth(start.getMonth() - count + 1);
    } else {
      start.setDate(start.getDate() - count + 1);
    }
    return { start: localDateKey(start), end: localDateKey(today) };
  }

  function localDateKey(date) {
    const year = date.getFullYear();
    const month = String(date.getMonth() + 1).padStart(2, "0");
    const day = String(date.getDate()).padStart(2, "0");
    return `${year}-${month}-${day}`;
  }

  function mondayKey(dateText) {
    const date = new Date(`${dateText}T00:00:00`);
    const day = date.getDay() || 7;
    date.setDate(date.getDate() - day + 1);
    const year = date.getFullYear();
    const month = String(date.getMonth() + 1).padStart(2, "0");
    const dateOfMonth = String(date.getDate()).padStart(2, "0");
    return `${year}-${month}-${dateOfMonth}`;
  }

  function aggregatePeriods() {
    const days = rangeDays(state.snapshot?.days || []);
    const groups = new Map(periodKeys().map(({ key }) => [key, []]));
    for (const day of days) {
      const key = state.mode === "day"
        ? day.date
        : state.mode === "week" ? mondayKey(day.date) : day.date.slice(0, 7);
      if (!groups.has(key)) groups.set(key, []);
      groups.get(key).push(day);
    }

    return [...groups.entries()].map(([key, groupDays]) => {
      const sorted = [...groupDays].sort((a, b) => a.date.localeCompare(b.date));
      const label = state.mode === "day" ? key.slice(5) : state.mode === "week" ? `${key.slice(5)} 周` : key;
      return periodFromDays(key, sorted, label);
    }).sort((a, b) => b.key.localeCompare(a.key));
  }

  function periodKeys() {
    const bounds = scopeBounds();
    const cursor = new Date(`${bounds.start}T00:00:00`);
    const end = new Date(`${bounds.end}T00:00:00`);
    const keys = [];
    while (cursor <= end) {
      keys.push({ key: state.mode === "month" ? localDateKey(cursor).slice(0, 7) : localDateKey(cursor) });
      if (state.mode === "month") cursor.setMonth(cursor.getMonth() + 1);
      else cursor.setDate(cursor.getDate() + (state.mode === "week" ? 7 : 1));
    }
    return keys;
  }

  function periodFromDays(key, days, label) {
    const period = {
      key, label, days, standard: emptyTier(), fast: emptyTier(), requests: 0, segments: []
    };
    for (const day of days) {
      addUsage(period.standard.usage, day.standard.usage);
      addUsage(period.fast.usage, day.fast.usage);
      addCost(period.standard.cost, day.standard.cost);
      addCost(period.fast.cost, day.fast.cost);
      period.requests += Number(day.requests || 0);
      (day.segments || []).forEach((segment) => {
        period.segments.push(segment);
      });
    }
    period.total = period.standard.usage.total + period.fast.usage.total;
    period.cost = emptyCost();
    addCost(period.cost, period.standard.cost);
    addCost(period.cost, period.fast.cost);
    return period;
  }

  function totalFromPeriods(periods) {
    const total = { standard: emptyTier(), fast: emptyTier(), requests: 0, cost: emptyCost() };
    periods.forEach((period) => {
      addUsage(total.standard.usage, period.standard.usage);
      addCost(total.standard.cost, period.standard.cost);
      addUsage(total.fast.usage, period.fast.usage);
      addCost(total.fast.cost, period.fast.cost);
      total.requests += period.requests;
    });
    addCost(total.cost, total.standard.cost);
    addCost(total.cost, total.fast.cost);
    total.tokens = total.standard.usage.total + total.fast.usage.total;
    return total;
  }

  function selectedPeriodDisplay(period) {
    if (!period) return "暂无选择";
    if (state.mode === "week" && period.days.length) {
      const sorted = [...period.days].sort((a, b) => a.date.localeCompare(b.date));
      return `${sorted[0].date.slice(5)} 至 ${sorted.at(-1).date.slice(5)}`;
    }
    return period.label;
  }

  function renderSnapshot(scrollToLatest = false) {
    updateScopeDescription();
    state.periods = aggregatePeriods();
    if (state.selectedDate) {
      const containingPeriod = state.periods.find((period) => period.days.some((day) => day.date === state.selectedDate));
      if (containingPeriod) state.selectedKey = containingPeriod.key;
    }
    const selectedPeriodExists = state.periods.some((period) => period.key === state.selectedKey);
    if (!selectedPeriodExists) {
      const latestPeriod = state.periods.find((period) => period.days.length) || state.periods[0];
      state.selectedKey = latestPeriod?.key || null;
      state.selectedDate = latestPeriod?.days.at(-1)?.date || null;
    }

    renderCurrentMode();
    const total = totalFromPeriods(state.periods);
    elements.totalTokens.textContent = formatToken(total.tokens);
    elements.requestCount.textContent = `${total.requests.toLocaleString("zh-CN")} 个请求`;
    elements.totalCost.textContent = formatCost(total.cost);
    elements.standardTokens.textContent = formatToken(total.standard.usage.total);
    elements.standardCost.textContent = `${formatCost(total.standard.cost)} · 已知费用`;
    elements.fastTokens.textContent = formatToken(total.fast.usage.total);
    elements.fastCost.textContent = `${formatCost(total.fast.cost)} · 已知费用`;
    renderUnknownCost(total.cost);

    renderChart(total, scrollToLatest || !selectedPeriodExists);
    renderDetails();
    renderDiagnostics();
  }

  function renderUnknownCost(cost) {
    const unknownModels = cost.unknownModels || [];
    const hasUnknown = !cost.complete;
    elements.unknownCostButton.classList.toggle("hidden", !hasUnknown);
    elements.costCaption.textContent = hasUnknown ? "存在未计价模型，实际费用不低于当前金额" : "单价见价格详情";
    const reason = unknownModels.length
      ? `未计价模型：${unknownModels.join(" / ")}`
      : "价格信息不完整（例如 Cache write 单价缺失）";
    elements.unknownCostPopover.innerHTML = hasUnknown
      ? `<strong>已知费用 ${escapeHtml(exactCost(cost))}</strong><span>${escapeHtml(reason)}</span><small>实际费用不低于当前显示金额</small>`
      : "";
    if (!hasUnknown) {
      elements.unknownCostPopover.classList.add("hidden");
      elements.unknownCostButton.setAttribute("aria-expanded", "false");
    }
  }

  function renderCurrentMode() {
    const tier = state.snapshot.currentTier || {};
    elements.currentMode.textContent = tier.label || "未知";
    elements.currentMode.className = `mode-value mode-${tier.tier || "unknown"}`;
    elements.currentModel.textContent = tier.model || "--";
    elements.modeChangedAt.textContent = tier.changedAt
      ? `最后记录于 ${formatDateTime(tier.changedAt)}`
      : "等待日志中的 tier 事件";
    elements.effectiveAt.textContent = new Intl.DateTimeFormat("zh-CN", {
      year: "numeric", month: "2-digit", day: "2-digit", hour: "2-digit", minute: "2-digit", second: "2-digit", hour12: false
    }).format(new Date(state.snapshot.fastEffectiveAt));
    elements.dataStatus.textContent = `本地日志：更新于 ${formatDateTime(state.snapshot.generatedAt)}`;
  }

  function renderChart(total, scrollToLatest = false) {
    elements.periodCount.textContent = `${state.periods.length} 个周期`;
    const previousScrollLeft = elements.trendChart.scrollLeft;
    const chartPeriods = [...state.periods].reverse();
    const maxToken = Math.max(...chartPeriods.map((period) => period.total), 1);
    const columns = chartPeriods.map((period) => {
      const height = period.total > 0 ? Math.max(2, Math.round(period.total / maxToken * 100)) : 0;
      const fastShare = period.total ? period.fast.usage.total / period.total : 0;
      const fastHeight = Math.round(fastShare * 100);
      const standardHeight = 100 - fastHeight;
      const accessibleLabel = `${period.label}，Token ${formatToken(period.total)}，费用 ${formatCost(period.cost)}`;
      return `<div class="period-column ${period.key === state.selectedKey ? "selected" : ""}" role="listitem" aria-label="${escapeHtml(accessibleLabel)}" data-key="${escapeHtml(period.key)}" tabindex="0">
        <div class="bar-area">
          <div class="bar-tooltip"><strong>${escapeHtml(period.label)}</strong><br>Token ${exactToken(period.total)}<br><span class="cost-highlight">费用 ${exactCost(period.cost)}</span></div>
          <div class="bar-stack ${period.total > 0 ? "" : "zero"}" style="height:${height}%">
            <div class="bar-fast" style="height:${fastHeight}%"></div>
            <div class="bar-standard" style="height:${standardHeight}%"></div>
          </div>
        </div>
        <div class="period-summary">
          <span class="period-label">${escapeHtml(period.label)}</span>
          <strong title="${exactToken(period.total)} Token">${formatToken(period.total)}</strong>
          <span class="period-cost" title="${escapeHtml(costExplanation(period.cost))}">${formatCost(period.cost)}</span>
        </div>
      </div>`;
    }).join("");
    elements.trendChart.innerHTML = `<div class="trend-chart-inner mode-${state.mode}">${columns}</div>`;
    elements.emptyChart.classList.toggle("hidden", chartPeriods.length > 0);
    elements.trendChart.classList.toggle("hidden", chartPeriods.length === 0);

    elements.trendChart.querySelectorAll(".period-column").forEach((column) => {
      const select = () => {
        state.selectedKey = column.dataset.key;
        const selectedPeriod = state.periods.find((period) => period.key === state.selectedKey);
        state.selectedDate = state.mode === "day"
          ? selectedPeriod?.days[0]?.date || null
          : selectedPeriod?.days.find((day) => day.date === state.selectedDate)?.date || selectedPeriod?.days.at(-1)?.date || null;
        renderChart(total);
        renderDetails(true);
      };
      column.addEventListener("click", select);
      column.addEventListener("keydown", (event) => {
        if (event.key === "Enter" || event.key === " ") { event.preventDefault(); select(); }
      });
    });

    requestAnimationFrame(() => {
      const maxScrollLeft = Math.max(0, elements.trendChart.scrollWidth - elements.trendChart.clientWidth);
      elements.trendChart.scrollLeft = scrollToLatest
        ? maxScrollLeft
        : Math.min(previousScrollLeft, maxScrollLeft);
    });

    const selectedPeriod = state.periods.find((period) => period.key === state.selectedKey);
    const selected = selectedPeriod || { label: "暂无选择", total: 0, standard: emptyTier(), fast: emptyTier(), cost: emptyCost() };
    const fastShare = selected.total ? selected.fast.usage.total / selected.total : 0;
    const standardShare = selected.total ? selected.standard.usage.total / selected.total : 0;
    const selectedLabel = selectedPeriodDisplay(selectedPeriod);
    elements.selectedPeriodLabel.textContent = selectedLabel;
    elements.selectedPeriodMetrics.textContent = `${formatToken(selected.total)} Token · ${formatCost(selected.cost)}`;
    elements.shareSubtitle.textContent = `${selectedLabel} · Token 与费用`;
    elements.standardSharePercent.textContent = `${(standardShare * 100).toFixed(1)}%`;
    elements.fastSharePercent.textContent = `${(fastShare * 100).toFixed(1)}%`;
    elements.standardShareBar.style.width = `${standardShare * 100}%`;
    elements.fastShareBar.style.width = `${fastShare * 100}%`;
    elements.standardShareTokens.textContent = formatToken(selected.standard.usage.total);
    elements.fastShareTokens.textContent = formatToken(selected.fast.usage.total);
    elements.standardShareTokens.title = `${exactToken(selected.standard.usage.total)} Token`;
    elements.fastShareTokens.title = `${exactToken(selected.fast.usage.total)} Token`;
    elements.standardShareCost.textContent = formatCost(selected.standard.cost);
    elements.fastShareCost.textContent = formatCost(selected.fast.cost);
    elements.standardShareCost.title = costExplanation(selected.standard.cost);
    elements.fastShareCost.title = costExplanation(selected.fast.cost);
    elements.selectedTotalCost.textContent = formatCost(selected.cost);
  }

  function renderDetails(scrollSelected = false) {
    const period = state.periods.find((item) => item.key === state.selectedKey);
    if (!period) {
      elements.detailBody.innerHTML = '<tr><td colspan="11" class="table-empty">暂无数据</td></tr>';
      elements.selectedCost.textContent = "--";
      return;
    }

    const detailPeriods = state.mode === "day" ? state.periods : [period];
    const detailTotal = totalFromPeriods(detailPeriods);
    const days = state.mode === "day"
      ? [...rangeDays(state.snapshot?.days || [])].sort((a, b) => b.date.localeCompare(a.date))
      : [...period.days].sort((a, b) => b.date.localeCompare(a.date));
    elements.detailTitle.textContent = state.mode === "day" ? "每日明细" : `${period.label} 每日明细`;
    elements.detailSubtitle.textContent = `${days.length} 天 · ${detailTotal.requests.toLocaleString("zh-CN")} 个请求 · 点击行查看分段`;
    elements.selectedCost.textContent = formatCost(detailTotal.cost);
    if (!days.length) {
      elements.detailBody.innerHTML = '<tr><td colspan="11" class="table-empty">该周期没有每日记录</td></tr>';
      return;
    }

    elements.detailBody.innerHTML = days.map((day) => {
      const totalTokens = Number(day.standard.usage.total || 0) + Number(day.fast.usage.total || 0);
      const totalUsage = emptyUsage();
      addUsage(totalUsage, day.standard.usage);
      addUsage(totalUsage, day.fast.usage);
      const totalCost = emptyCost();
      addCost(totalCost, day.standard.cost);
      addCost(totalCost, day.fast.cost);
      const selected = day.date === state.selectedDate;
      return `<tr class="detail-row ${selected ? "selected" : ""}" data-detail-date="${escapeHtml(day.date)}" tabindex="0" aria-label="${escapeHtml(`${day.date}，${exactToken(totalTokens)} Token，费用 ${exactCost(totalCost)}，打开计费分段详情`)}">
        <td><span class="row-date">${escapeHtml(day.date)}</span><span class="row-chevron" aria-hidden="true">›</span></td>
        <td class="numeric" title="${exactToken(totalTokens)} Token">${formatToken(totalTokens)}</td>
        <td class="numeric" title="${exactToken(totalUsage.input)} Token">${formatToken(totalUsage.input)}</td>
        <td class="numeric" title="${exactToken(totalUsage.output)} Token">${formatToken(totalUsage.output)}</td>
        <td class="numeric" title="${exactToken(totalUsage.cached)} Token">${formatToken(totalUsage.cached)}</td>
        <td class="numeric hit-rate">${formatHitRate(totalUsage)}</td>
        <td class="numeric" title="${exactToken(totalUsage.reasoning)} Token">${formatToken(totalUsage.reasoning)}</td>
        <td class="numeric" title="${escapeHtml(`${exactToken(day.standard.usage.total)} Token；${costExplanation(day.standard.cost)}`)}"><span class="daily-tier-value tier-standard">${formatToken(day.standard.usage.total)}</span><span class="daily-tier-cost">${formatCost(day.standard.cost)}</span></td>
        <td class="numeric" title="${escapeHtml(`${exactToken(day.fast.usage.total)} Token；${costExplanation(day.fast.cost)}`)}"><span class="daily-tier-value tier-fast">${formatToken(day.fast.usage.total)}</span><span class="daily-tier-cost">${formatCost(day.fast.cost)}</span></td>
        <td class="numeric">${Number(day.requests || 0).toLocaleString("zh-CN")}</td>
        <td class="numeric cost-highlight" title="${escapeHtml(costExplanation(totalCost))}">${formatCost(totalCost)}</td>
      </tr>`;
    }).join("");

    elements.detailBody.querySelectorAll(".detail-row").forEach((row) => {
      const open = () => {
        state.selectedDate = row.dataset.detailDate;
        const containingPeriod = state.periods.find((item) => item.days.some((day) => day.date === state.selectedDate));
        if (containingPeriod) state.selectedKey = containingPeriod.key;
        renderChart(totalFromPeriods(state.periods));
        elements.detailBody.querySelectorAll(".detail-row").forEach((item) => item.classList.toggle("selected", item === row));
        openSegmentDetails(row.dataset.detailDate, row);
      };
      row.addEventListener("click", open);
      row.addEventListener("keydown", (event) => {
        if (event.key === "Enter" || event.key === " ") { event.preventDefault(); open(); }
      });
    });
    if (scrollSelected) requestAnimationFrame(() => elements.detailBody.querySelector(".detail-row.selected")?.scrollIntoView({ block: "nearest", behavior: "smooth" }));
  }

  function openSegmentDetails(dateText, trigger) {
    const day = (state.snapshot?.days || []).find((item) => item.date === dateText);
    if (!day) return;

    const totalCost = emptyCost();
    addCost(totalCost, day.standard.cost);
    addCost(totalCost, day.fast.cost);
    const totalTokens = Number(day.standard.usage.total || 0) + Number(day.fast.usage.total || 0);
    elements.segmentTitle.textContent = `${dateText} 计费分段详情`;
    elements.segmentSubtitle.textContent = `${Number(day.requests || 0).toLocaleString("zh-CN")} 个请求 · ${formatToken(totalTokens)} Token`;
    elements.segmentCost.textContent = formatCost(totalCost);

    const segments = [...(day.segments || [])].sort((a, b) => new Date(b.startedAt) - new Date(a.startedAt));
    elements.segmentBody.innerHTML = segments.length ? segments.map((segment) => {
      const modelNames = (segment.models || []).map((model) => model.name).join(" / ") || "unknown";
      const time = formatTime(segment.startedAt) === formatTime(segment.endedAt)
        ? formatTime(segment.startedAt)
        : `${formatTime(segment.startedAt)}–${formatTime(segment.endedAt)}`;
      return `<tr>
        <td><span class="tier-chip tier-${segment.tier}"><i class="legend-dot ${segment.tier === "fast" ? "fast-dot" : "standard-dot"}"></i>${escapeHtml(segment.tierLabel)}</span></td>
        <td>${escapeHtml(time)}</td>
        <td title="${escapeHtml(modelNames)}">${escapeHtml(modelNames)}</td>
        <td class="numeric" title="${exactToken(segment.usage.total)} Token">${formatToken(segment.usage.total)}</td>
        <td class="numeric" title="${exactToken(segment.usage.input)} Token">${formatToken(segment.usage.input)}</td>
        <td class="numeric" title="${exactToken(segment.usage.output)} Token">${formatToken(segment.usage.output)}</td>
        <td class="numeric" title="${exactToken(segment.usage.cached)} Token">${formatToken(segment.usage.cached)}</td>
        <td class="numeric hit-rate">${formatHitRate(segment.usage)}</td>
        <td class="numeric">${formatToken(segment.usage.reasoning)}</td>
        <td class="numeric cost-highlight" title="${escapeHtml(costExplanation(segment.cost))}">${formatCost(segment.cost)}</td>
      </tr>`;
    }).join("") : '<tr><td colspan="10" class="table-empty">当天没有计费分段</td></tr>';

    state.dialogReturnFocus = trigger || document.activeElement;
    elements.segmentDialog.showModal();
    elements.closeSegmentButton.focus();
  }

  function renderDiagnostics() {
    const info = state.snapshot.diagnostics || {};
    const failed = Number(info.filesFailed || 0);
    elements.diagnostics.textContent = `读取 ${Number(info.filesRead || 0).toLocaleString("zh-CN")} 个日志${failed ? ` · 失败 ${failed}` : ""}`;
    elements.footerStatus.textContent = `数据源：${state.snapshot.sessionsPath}`;
  }

  function renderPricing() {
    const bounds = scopeBounds();
    const today = localDateKey(new Date());
    const checkedText = state.pricingCheckedAt ? ` · 在线核对 ${formatDateTime(state.pricingCheckedAt)}` : "";
    const updatedText = state.pricingHistoryUpdatedAt ? ` · 历史更新 ${formatDateTime(state.pricingHistoryUpdatedAt)}` : "";
    elements.pricingSubtitle.textContent = `统计范围 ${bounds.start} 至 ${bounds.end} · 单位：美元 / 1M Token${checkedText}${updatedText}`;
    const rows = state.pricing
      .filter((row) => row.effectiveDate <= bounds.end && (!row.endDate || row.endDate >= bounds.start))
      .map((row) => ({
        ...row,
        current: row.effectiveDate <= today && (!row.endDate || row.endDate >= today)
      }))
      .sort((a, b) => Number(b.current) - Number(a.current) || b.effectiveDate.localeCompare(a.effectiveDate) || a.model.localeCompare(b.model));
    elements.pricingBody.innerHTML = rows.length ? rows.map((row) => `<tr class="${row.current ? "current-price" : "historical-price"}">
      <td><span class="price-status ${row.current ? "current" : "range"}">${row.current ? "当前" : "范围有效"}</span></td>
      <td>${escapeHtml(row.model)}</td>
      <td><span class="tier-chip tier-${row.tier}"><i class="legend-dot ${row.tier === "fast" ? "fast-dot" : "standard-dot"}"></i>${escapeHtml(row.tierLabel)}</span></td>
      <td>${escapeHtml(row.effectiveDate < bounds.start ? bounds.start : row.effectiveDate)}<br>至<br>${escapeHtml(!row.endDate || row.endDate > bounds.end ? bounds.end : row.endDate)}</td>
      <td>${Number(row.input).toFixed(2)}</td>
      <td>${Number(row.cached).toFixed(2)}</td>
      <td>${row.cacheWrite == null ? "--" : Number(row.cacheWrite).toFixed(2)}</td>
      <td>${Number(row.output).toFixed(2)}</td>
    </tr>`).join("") : '<tr><td colspan="8" class="table-empty">该范围没有生效价格</td></tr>';
  }

  function setLoading(loading) {
    elements.refreshButton.disabled = loading;
    elements.refreshButton.classList.toggle("loading", loading);
    elements.dataStatus.textContent = loading ? "本地日志：正在读取…" : elements.dataStatus.textContent;
  }

  function setPricingLoading(loading) {
    elements.pricingRefreshButton.disabled = loading;
    elements.pricingRefreshButton.classList.toggle("loading", loading);
    if (loading) elements.pricingStatus.textContent = "官方价格：正在在线核对…";
  }

  function showToast(message, error = false) {
    elements.toast.textContent = message;
    elements.toast.classList.toggle("error", error);
    elements.toast.classList.add("show");
    window.clearTimeout(showToast.timer);
    showToast.timer = window.setTimeout(() => elements.toast.classList.remove("show"), 3600);
  }

  function post(type, payload = null) {
    if (window.chrome?.webview) {
      window.chrome.webview.postMessage({ type, payload });
    }
  }

  window.chrome?.webview?.addEventListener("message", (event) => {
    const message = event.data || {};
    if (message.type === "loading") {
      setLoading(true);
      return;
    }
    if (message.type === "snapshot") {
      state.snapshot = message.payload;
      state.pricing = message.payload.pricing || [];
      setLoading(false);
      setPricingLoading(false);
      renderSnapshot();
      renderPricing();
      return;
    }
    if (message.type === "pricingLoading") {
      setPricingLoading(true);
      return;
    }
    if (message.type === "pricing") {
      state.pricing = message.payload?.items || [];
      state.pricingCheckedAt = message.payload?.checkedAt || null;
      state.pricingHistoryUpdatedAt = message.payload?.historyUpdatedAt || null;
      setPricingLoading(false);
      elements.pricingStatus.textContent = `官方价格：核对于 ${formatDateTime(state.pricingCheckedAt)}`;
      renderPricing();
      const trigger = message.payload?.trigger || "manual";
      if (message.payload?.changed) showToast("官方价格已更新，正在重算费用");
      else if (trigger === "manual") showToast("官方价格已是最新");
      return;
    }
    if (message.type === "pricingError") {
      setPricingLoading(false);
      elements.pricingStatus.textContent = "官方价格：在线核对失败，本地历史仍有效";
      showToast("在线核对失败，本地价格历史仍有效", true);
      return;
    }
    if (message.type === "refreshError") {
      setLoading(false);
      showToast(message.message || "本地日志读取失败，已保留上一次数据", true);
      elements.dataStatus.textContent = "本地日志：读取失败，保留上一次数据";
      return;
    }
    if (message.type === "error") {
      setLoading(false);
      setPricingLoading(false);
      showToast(message.message || "操作失败", true);
      return;
    }
    if (message.type === "exported") {
      showToast(`已导出 ${message.range}（${message.startDate} 至 ${message.endDate}）：${message.path}`);
    }
  });

  document.querySelectorAll("[data-mode]").forEach((button) => {
    button.addEventListener("click", () => {
      state.mode = button.dataset.mode;
      document.querySelectorAll("[data-mode]").forEach((item) => item.classList.toggle("active", item === button));
      renderRangeOptions(true);
      state.selectedKey = null;
      state.selectedDate = null;
      if (state.snapshot) renderSnapshot(true);
    });
  });

  elements.rangeSelect.addEventListener("change", () => {
    state.range = elements.rangeSelect.value;
    state.selectedKey = null;
    state.selectedDate = null;
    if (state.snapshot) { renderSnapshot(true); renderPricing(); }
  });
  elements.refreshButton.addEventListener("click", () => post("refresh"));
  elements.pricingRefreshButton.addEventListener("click", () => post("refreshPricing", "manual"));
  elements.exportButton.addEventListener("click", () => post("exportCsv", `${state.mode}:${state.range}`));
  elements.openSessionsButton.addEventListener("click", () => post("openSessions"));
  elements.pricingButton.addEventListener("click", () => {
    state.dialogReturnFocus = elements.pricingButton;
    renderPricing();
    elements.pricingDialog.showModal();
    elements.closePricingButton.focus();
    post("refreshPricing", "open");
  });
  elements.closePricingButton.addEventListener("click", () => elements.pricingDialog.close());
  elements.pricingDialog.addEventListener("click", (event) => {
    if (event.target === elements.pricingDialog) elements.pricingDialog.close();
  });
  elements.closeSegmentButton.addEventListener("click", () => elements.segmentDialog.close());
  elements.segmentDialog.addEventListener("click", (event) => {
    if (event.target === elements.segmentDialog) elements.segmentDialog.close();
  });
  [elements.pricingDialog, elements.segmentDialog].forEach((dialog) => {
    dialog.addEventListener("close", () => {
      if (state.dialogReturnFocus instanceof HTMLElement) state.dialogReturnFocus.focus();
      state.dialogReturnFocus = null;
    });
  });
  elements.unknownCostButton.addEventListener("click", () => {
    const opening = elements.unknownCostPopover.classList.contains("hidden");
    elements.unknownCostPopover.classList.toggle("hidden", !opening);
    elements.unknownCostButton.setAttribute("aria-expanded", String(opening));
  });
  document.addEventListener("click", (event) => {
    if (!elements.unknownCostPopover.contains(event.target) && event.target !== elements.unknownCostButton) {
      elements.unknownCostPopover.classList.add("hidden");
      elements.unknownCostButton.setAttribute("aria-expanded", "false");
    }
  });
})();
