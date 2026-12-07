// UI/wwwroot/Admin/assets/js/users-management.js
// Plain JavaScript (no jQuery). Its only job: ask for confirmation, then POST lock/unlock.
(function () {
    var table = document.getElementById('usersTable');
    if (!table) return;

    function postAction(url, userId) {
        var tokenInput = document.querySelector('input[name="__RequestVerificationToken"]');
        var form = document.createElement('form');
        form.method = 'POST';
        form.action = url;

        var fields = {
            id: userId,
            page: table.dataset.page,
            search: table.dataset.search || '',
            __RequestVerificationToken: tokenInput ? tokenInput.value : ''
        };

        Object.keys(fields).forEach(function (name) {
            var input = document.createElement('input');
            input.type = 'hidden';
            input.name = name;
            input.value = fields[name];
            form.appendChild(input);
        });

        document.body.appendChild(form);
        form.submit();
    }

    table.addEventListener('click', function (e) {
        var button = e.target.closest('.btn-lock, .btn-unlock');
        if (!button) return;

        var isLock = button.classList.contains('btn-lock');
        var url = isLock ? table.dataset.lockUrl : table.dataset.unlockUrl;
        var text = isLock ? table.dataset.lockText : table.dataset.unlockText;
        var confirmButton = isLock ? table.dataset.lockButton : table.dataset.unlockButton;

        showAlert.Confirm(table.dataset.lockTitle, text, confirmButton, function (confirmed) {
            if (confirmed) postAction(url, button.dataset.id);
        });
    });
})();





























// // Users Management JavaScript
// $(document).ready(function () {
//     // Lock user confirmation
//     $('.btn-lock').on('click', function (e) {
//         e.preventDefault();
//         var userId = $(this).data('id');
//         var lockUrl = window.userManagementUrls.lockUrl;

//         showAlert.Confirm(
//             'Are you sure?',
//             'You want to lock this user account?',
//             'Yes, Lock it!',
//             function (result) {
//                 if (result) {
//                     // Create a form and submit it
//                     var form = $('<form>', {
//                         'method': 'POST',
//                         'action': lockUrl
//                     });

//                     var tokenInput = $('<input>', {
//                         'type': 'hidden',
//                         'name': '__RequestVerificationToken',
//                         'value': $('input[name="__RequestVerificationToken"]').val()
//                     });

//                     var idInput = $('<input>', {
//                         'type': 'hidden',
//                         'name': 'id',
//                         'value': userId
//                     });

//                     form.append(tokenInput).append(idInput);
//                     $('body').append(form);
//                     form.submit();
//                 }
//             }
//         );
//     });

//     // Unlock user confirmation
//     $('.btn-unlock').on('click', function (e) {
//         e.preventDefault();
//         var userId = $(this).data('id');
//         var unlockUrl = window.userManagementUrls.unlockUrl;

//         showAlert.Confirm(
//             'Are you sure?',
//             'You want to unlock this user account?',
//             'Yes, Unlock it!',
//             function (result) {
//                 if (result) {
//                     // Create a form and submit it
//                     var form = $('<form>', {
//                         'method': 'POST',
//                         'action': unlockUrl
//                     });

//                     var tokenInput = $('<input>', {
//                         'type': 'hidden',
//                         'name': '__RequestVerificationToken',
//                         'value': $('input[name="__RequestVerificationToken"]').val()
//                     });

//                     var idInput = $('<input>', {
//                         'type': 'hidden',
//                         'name': 'id',
//                         'value': userId
//                     });

//                     form.append(tokenInput).append(idInput);
//                     $('body').append(form);
//                     form.submit();
//                 }
//             }
//         );
//     });
// });
