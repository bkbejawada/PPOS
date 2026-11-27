// Progressive disclosure: elements with data-show-when="fieldName=value1|value2" or "fieldName:checked"
(function () {
    function evalRule(form, rule) {
        if (rule.endsWith(':checked')) {
            var el = form.querySelector('[name="' + rule.replace(':checked', '') + '"][type=checkbox]');
            return !!(el && el.checked);
        }
        var parts = rule.split('='), name = parts[0], values = parts[1].split('|');
        var els = form.querySelectorAll('[name="' + name + '"]');
        for (var i = 0; i < els.length; i++) {
            var e = els[i];
            if ((e.type === 'radio' || e.type === 'checkbox')) { if (e.checked && values.indexOf(e.value) >= 0) return true; }
            else if (values.indexOf(e.value) >= 0) return true;
        }
        return false;
    }
    function refresh(form) {
        form.querySelectorAll('[data-show-when]').forEach(function (el) {
            var show = evalRule(form, el.getAttribute('data-show-when'));
            el.style.display = show ? '' : 'none';
        });
    }
    document.querySelectorAll('form').forEach(function (f) {
        if (!f.querySelector('[data-show-when]')) return;
        f.addEventListener('change', function () { refresh(f); });
        refresh(f);
    });

    // Password strength meter
    document.querySelectorAll('[data-pw-meter]').forEach(function (input) {
        var bar = document.querySelector(input.getAttribute('data-pw-meter'));
        if (!bar) return;
        input.addEventListener('input', function () {
            var v = input.value, s = 0;
            if (v.length >= 10) s++; if (/[A-Z]/.test(v)) s++; if (/[a-z]/.test(v)) s++; if (/\d/.test(v)) s++; if (/[^A-Za-z0-9]/.test(v)) s++;
            bar.style.width = (s * 20) + '%';
            bar.style.background = s < 3 ? '#c42b1c' : s < 5 ? '#b7791f' : '#107c41';
        });
    });

    // Warn about unsaved changes in the wizard
    var dirtyForm = document.querySelector('form[data-dirty-check]');
    if (dirtyForm) {
        var dirty = false;
        dirtyForm.addEventListener('input', function () { dirty = true; });
        dirtyForm.addEventListener('submit', function () { dirty = false; });
        window.addEventListener('beforeunload', function (e) { if (dirty) { e.preventDefault(); e.returnValue = ''; } });
    }

    // Drag & drop upload with progress
    document.querySelectorAll('.dropzone').forEach(function (zone) {
        var input = zone.querySelector('input[type=file]');
        var bar = zone.querySelector('.up-progress');
        var fill = bar ? bar.firstElementChild : null;
        var msg = zone.querySelector('.dz-msg');
        zone.addEventListener('click', function (e) { if (e.target === zone || e.target.closest('.dz-msg')) input.click(); });
        ['dragenter', 'dragover'].forEach(function (ev) { zone.addEventListener(ev, function (e) { e.preventDefault(); zone.classList.add('drag'); }); });
        ['dragleave', 'drop'].forEach(function (ev) { zone.addEventListener(ev, function (e) { e.preventDefault(); zone.classList.remove('drag'); }); });
        zone.addEventListener('drop', function (e) { if (e.dataTransfer.files.length) upload(e.dataTransfer.files); });
        input.addEventListener('change', function () { if (input.files.length) upload(input.files); });

        function upload(files) {
            var list = Array.prototype.slice.call(files);
            if (zone.dataset.multiple !== 'true') list = list.slice(0, 1);
            var i = 0;
            function next() {
                if (i >= list.length) { location.reload(); return; }
                var file = list[i++];
                var fd = new FormData();
                fd.append('file', file);
                fd.append('docType', zone.dataset.docType);
                fd.append('__RequestVerificationToken', document.querySelector('input[name=__RequestVerificationToken]').value);
                var xhr = new XMLHttpRequest();
                xhr.open('POST', zone.dataset.url);
                bar.style.display = 'block';
                msg.textContent = 'Uploading ' + file.name + '…';
                xhr.upload.onprogress = function (e) { if (e.lengthComputable) fill.style.width = Math.round(e.loaded / e.total * 100) + '%'; };
                xhr.onload = function () {
                    var res = {}; try { res = JSON.parse(xhr.responseText); } catch (ex) { }
                    if (xhr.status === 200 && res.ok) { fill.style.width = '100%'; next(); }
                    else { bar.style.display = 'none'; msg.innerHTML = '<span class="text-danger">' + (res.error || 'Upload failed. Please try again.') + '</span>'; }
                };
                xhr.onerror = function () { msg.innerHTML = '<span class="text-danger">Network error. Please try again.</span>'; };
                xhr.send(fd);
            }
            next();
        }
    });

    // Document preview modal
    document.addEventListener('click', function (e) {
        var a = e.target.closest('[data-preview]');
        if (!a) return;
        e.preventDefault();
        var modal = document.getElementById('previewModal');
        if (!modal || !window.bootstrap) { window.open(a.getAttribute('href'), '_blank'); return; }
        var type = a.getAttribute('data-preview');
        var body = modal.querySelector('.modal-body');
        modal.querySelector('.modal-title').textContent = a.getAttribute('data-name') || 'Preview';
        modal.querySelector('.dl-link').setAttribute('href', a.getAttribute('data-download'));
        body.innerHTML = type.indexOf('image') === 0
            ? '<div class="text-center p-3"><img src="' + a.getAttribute('href') + '" style="max-width:100%;max-height:70vh" alt="preview"></div>'
            : type === 'application/pdf'
                ? '<iframe class="preview-frame" src="' + a.getAttribute('href') + '"></iframe>'
                : '<div class="empty">Preview is not available for this file type. Use Download instead.</div>';
        bootstrap.Modal.getOrCreateInstance(modal).show();
    });

    // Table quick search
    document.querySelectorAll('[data-table-search]').forEach(function (inp) {
        var table = document.querySelector(inp.getAttribute('data-table-search'));
        inp.addEventListener('input', function () {
            var q = inp.value.toLowerCase();
            table.querySelectorAll('tbody tr').forEach(function (tr) { tr.style.display = tr.textContent.toLowerCase().indexOf(q) >= 0 ? '' : 'none'; });
        });
    });
})();
