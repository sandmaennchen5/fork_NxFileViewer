(() => {
    const editor = document.querySelector('#badge-editor');
    const choice = document.querySelector('#badge-choice');
    const name = document.querySelector('#badge-name');
    const labelColor = document.querySelector('#badge-label-color');
    const valueColor = document.querySelector('#badge-value-color');
    const style = document.querySelector('#badge-style');
    const statistics = document.querySelector('#badge-statistics');
    const days = document.querySelector('#badge-days');
    const statisticValue = document.querySelector('#badge-statistic-value');
    const statisticValueRow = document.querySelector('#badge-statistic-value-row');
    const markdown = document.querySelector('#badge-markdown');
    const preview = document.querySelectorAll('#badge-preview img');
    const status = document.querySelector('#badge-copy-status');
    const drafts = new Map();
    const hex = /^#?[0-9a-f]{6}$/i;
    let timer;

    function render() {
        const option = choice.selectedOptions[0];
        const url = new URL(option.dataset.url);
        if (option.dataset.statistics) {
            const source = new URL(url.searchParams.get('url'));
            if (days.value && days.validity.valid) source.searchParams.set('tage', days.value);
            if (option.dataset.statistics === 'breakdown') {
                const value = statisticValue.value.trim();
                if (value) {
                    source.searchParams.delete('kombiniert');
                    source.searchParams.set('wert', value);
                } else {
                    source.searchParams.delete('wert');
                    source.searchParams.set('kombiniert', '1');
                }
            }
            url.searchParams.set('url', source.href);
        }
        const label = name.value.trim();
        if (label) url.searchParams.set('label', label);
        for (const [parameter, input] of [['labelColor', labelColor], ['color', valueColor]]) {
            if (hex.test(input.value)) url.searchParams.set(parameter, input.value.replace(/^#/, ''));
        }
        url.searchParams.set('style', style.value);
        const image = preview[Number(option.value)];
        if (image.src !== url.href) image.src = url.href;
        image.alt = label || option.textContent;
        const alt = image.alt.replace(/[\x5c\[\]]/g, '\\$&');
        const badge = '![' + alt + '](' + url.href + ')';
        markdown.value = option.dataset.link ? '[' + badge + '](' + option.dataset.link + ')' : badge;
    }

    function load() {
        clearTimeout(timer);
        const option = choice.selectedOptions[0];
        const url = new URL(option.dataset.url);
        const color = key => {
            const value = url.searchParams.get(key) || '';
            return hex.test(value) ? '#' + value.replace(/^#/, '') : '';
        };
        const source = option.dataset.statistics ? new URL(url.searchParams.get('url')) : null;
        statistics.hidden = !source;
        statisticValueRow.hidden = option.dataset.statistics !== 'breakdown';
        [name.value, labelColor.value, valueColor.value, style.value, days.value, statisticValue.value] = drafts.get(choice.value) || [
            url.searchParams.get('label') || (source ? '' : option.textContent), color('labelColor'), color('color'),
            url.searchParams.get('style') || 'flat-square', source?.searchParams.get('tage') || '',
            source?.searchParams.get('wert') || ''
        ];
        status.textContent = '';
        render();
    }

    editor.addEventListener('submit', event => event.preventDefault());
    editor.addEventListener('input', event => {
        if (event.target === choice) return;
        drafts.set(choice.value, [name.value, labelColor.value, valueColor.value, style.value, days.value, statisticValue.value]);
        status.textContent = '';
        clearTimeout(timer);
        timer = setTimeout(render, 300);
    });
    choice.addEventListener('change', load);
    document.querySelector('#badge-reset').addEventListener('click', () => {
        drafts.delete(choice.value);
        load();
    });
    document.querySelector('#badge-copy').addEventListener('click', async () => {
        clearTimeout(timer);
        render();
        markdown.select();
        try {
            await navigator.clipboard.writeText(markdown.value);
            status.textContent = '✓';
        } catch {
            // The selected text can still be copied using the browser.
        }
    });
    load();
})();

