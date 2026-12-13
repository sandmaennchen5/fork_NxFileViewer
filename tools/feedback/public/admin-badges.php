<?php
declare(strict_types=1);

if (!defined('NX_ADMIN_PROJECT_BADGES')) {
    http_response_code(404);
    exit;
}
$badges = json_decode(file_get_contents(dirname(__DIR__).'/store/project-badges.json'), true, flags: JSON_THROW_ON_ERROR);
?>
<h2><?=webT('Projekt-Badges')?></h2>
<p id="badge-preview" aria-label="<?=webT('Badge-Vorschau')?>"><?php foreach ($badges as $badge): ?>
<img loading="lazy" src="<?=adminEscape($badge['url'])?>" alt="<?=adminEscape($badge['label'])?>">
<?php endforeach ?></p>
<form id="badge-editor">
    <label><?=webT('Badge')?>
        <select id="badge-choice">
            <?php foreach ($badges as $index => $badge): ?>
            <option value="<?=$index?>" data-url="<?=adminEscape($badge['url'])?>" data-link="<?=adminEscape($badge['link'] ?? '')?>" data-statistics="<?=adminEscape($badge['statistics'] ?? '')?>"><?=adminEscape($badge['label'])?></option>
            <?php endforeach ?>
        </select>
    </label>
    <div style="display:flex;flex-wrap:wrap;gap:12px">
        <label><?=webT('Badge-Name')?> <input id="badge-name" maxlength="80"></label>
        <label><?=webT('Farbe links')?> <input id="badge-label-color" placeholder="#555555" maxlength="7" pattern="#?[0-9A-Fa-f]{6}"></label>
        <label><?=webT('Farbe rechts')?> <input id="badge-value-color" placeholder="#2563eb" maxlength="7" pattern="#?[0-9A-Fa-f]{6}"></label>
        <label><?=webT('Stil')?>
            <select id="badge-style">
                <option value="flat-square">Flat square</option>
                <option value="flat">Flat</option>
                <option value="plastic">Plastic</option>
                <option value="for-the-badge">For the badge</option>
                <option value="social">Social</option>
            </select>
        </label>
    </div>
    <div id="badge-statistics" hidden>
        <label><?=webT('Badge-Zeitraum (Tage)')?> <input id="badge-days" type="number" min="1" max="3650" step="1"></label>
        <label id="badge-statistic-value-row"><?=webT('Einzelwert (optional)')?>
            <input id="badge-statistic-value" maxlength="160" placeholder="<?=webT('Leer für die Verteilung')?>">
        </label>
    </div>
    <label>Markdown
        <textarea id="badge-markdown" readonly rows="3" style="display:block;width:100%;box-sizing:border-box"></textarea>
    </label>
    <button id="badge-copy" type="button"><?=webT('Markdown kopieren')?></button>
    <button id="badge-reset" type="button"><?=webT('Badge zurücksetzen')?></button>
    <output id="badge-copy-status" aria-live="polite"></output>
</form>
<script src="/assets/project-badges.js" defer></script>

