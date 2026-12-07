
/* eslint-disable no-undef */

// ShipmentApiClient: thin adapter that reuses ApiClient and normalizes responses.
// ✅ UPDATED: All WebApi calls now pass useJwt=true for Bearer token authentication

const ShipmentApiClient = (function () {
    'use strict';

    const client = {
        apiListUrl: 'api/Shipments',
        apiCreateUrl: 'api/Shipments/Create',

        _getAntiForgeryHeaders() {
            if (typeof ApiClient !== 'undefined' && typeof ApiClient.getAntiForgeryHeaders === 'function') {
                try { return ApiClient.getAntiForgeryHeaders(); } catch { /* ignore */ }
            }
            const tokenEl = document.querySelector('input[name="__RequestVerificationToken"]');
            return tokenEl && tokenEl.value ? { 'RequestVerificationToken': tokenEl.value } : {};
        },

        normalizeResponse: function (payload) {
            if (payload === null || payload === undefined) return { success: true, message: null, data: null, errors: null, raw: payload };
            const success = !!(payload === true || payload === 'true' || payload?.IsSuccess === true || payload?.isSuccess === true || payload?.success === true || payload?.Success === true);
            const message = payload?.Message || payload?.message || payload?.Title || payload?.title || null;
            const data = payload?.Data ?? payload?.data ?? payload;
            const errors = payload?.Errors || payload?.errors || null;
            return { success, message, data, errors, raw: payload };
        },

        // ✅ UPDATED: Now passes useJwt=true to attach Bearer token
        _getJson: function (url) {
            if (typeof ApiClient !== 'undefined' && typeof ApiClient.getJson === 'function') {
                return ApiClient.getJson(url, true);  // ✅ CHANGED: Added true for JWT
            }
            return fetch(url, { credentials: 'include' })
                .then(resp => {
                    if (resp.ok) return resp.json().catch(() => ({}));
                    return resp.json().then(err => Promise.reject(err));
                });
        },

        // ✅ UPDATED: Now passes useJwt=true to attach Bearer token
        _postJson: function (url, payload) {
            if (typeof ApiClient !== 'undefined' && typeof ApiClient.postJson === 'function') {
                return ApiClient.postJson(url, payload, true);  // ✅ CHANGED: Added true for JWT
            }
            const headers = Object.assign({ 'Content-Type': 'application/json' }, this._getAntiForgeryHeaders());
            return fetch(url, {
                method: 'POST',
                headers: headers,
                body: payload !== null && payload !== undefined ? JSON.stringify(payload) : null,
                credentials: 'include'
            }).then(async resp => {
                const text = await resp.text().catch(() => null);
                let json = null;
                try { json = text ? JSON.parse(text) : null; } catch { json = null; }

                if (resp.ok) return json ?? {};
                const err = new Error('Request failed: ' + resp.status);
                err.status = resp.status;
                err.responseJSON = json || null;
                err.responseText = text || null;
                throw err;
            });
        },

        // ✅ UPDATED: Now passes useJwt=true to attach Bearer token
        _putJson: function (url, payload) {
            if (typeof ApiClient !== 'undefined' && typeof ApiClient.request === 'function') {
                return ApiClient.request('PUT', url, payload, true).then(r => r.response);  // ✅ CHANGED: Added true for JWT
            }
            const headers = Object.assign({ 'Content-Type': 'application/json' }, this._getAntiForgeryHeaders());

            return fetch(url, {
                method: 'PUT',
                headers: headers,
                credentials: 'include',
                body: payload !== null && payload !== undefined ? JSON.stringify(payload) : null
            }).then(async resp => {
                const text = await resp.text().catch(() => null);
                let json = null;
                try { json = text ? JSON.parse(text) : null; } catch { json = null; }

                if (resp.ok) return json ?? {};
                const err = new Error('Request failed: ' + resp.status);
                err.status = resp.status;
                err.responseJSON = json || null;
                err.responseText = text || null;
                throw err;
            });
        },

        // ---------------------------------------------------------------------
        // Status transitions: ONE WebApi endpoint per status, each protected by its own roles.
        //   POST api/Shipments/{id}/update      (owner or Admin, full DTO in the body)
        //   POST api/Shipments/{id}/approve     (Admin, Reviewer)
        //   POST api/Shipments/{id}/ready       (Admin, Operation)      ?carrierId=
        //   POST api/Shipments/{id}/shipped     (Admin, OperationManager)
        //   POST api/Shipments/{id}/delivered   (Admin, OperationManager)
        //   POST api/Shipments/{id}/return      (Admin, OperationManager)  body { reason }
        //   POST api/Shipments/{id}/cancel      (Admin)                    body { reason }
        //   POST api/Shipments/{id}/delete      (Admin)
        // A 403 means "logged in, but your role is not allowed": we turn it into a friendly message.
        // ---------------------------------------------------------------------

        // Shipment status numbers (same as ShipmentStatusEnum in C#).
        STATE: { Deleted: 0, Created: 1, Updated: 2, Approved: 3, ReadyForShipping: 4, Shipped: 5, Delivered: 6, Cancelled: 7, Returned: 8 },

        // Single place that sends a transition request and improves the 403 message.
        _transition: function (id, action, body) {
            if (!id) return Promise.reject(new Error('Invalid id'));
            if (typeof ApiClient === 'undefined' || typeof ApiClient.postJson !== 'function')
                return Promise.reject(new Error('ApiClient is not available'));

            const url = `${this.apiListUrl}/${encodeURIComponent(id)}/${action}`;
            return ApiClient.postJson(url, body ?? null, true).catch(err => {
                if (err && err.status === 403) {
                    const texts = window.AppResourceAlerts || {};
                    err.message = texts.forbidden || 'You do not have permission to do this action.';
                }
                throw err;
            });
        },

        // Edit a shipment. The server forces the status to Updated and checks the id in the URL matches the body.
        update: function (id, shipmentDto) {
            const dto = Object.assign({}, shipmentDto || {}, { Id: id });
            return this._transition(id, 'update', dto);
        },

        _extractData(payload) {
            if (payload === null || payload === undefined) return [];
            if (Array.isArray(payload)) return payload;
            if (payload.Data || payload.data) return payload.Data || payload.data;
            if (payload.IsSuccess || payload.isSuccess || payload.success) {
                return payload.Data || payload.data || [];
            }
            return payload;
        },

        _ensureStatus(item) {
            if (item === null || item === undefined) return item;
            if (item.Status || item.status) {
                item.Status = item.Status || item.status;
                return item;
            }

            const cs = (item.CurrentState !== undefined) ? item.CurrentState : (item.currentState !== undefined ? item.currentState : null);
            if (cs !== null && cs !== undefined) {
                item.Status = (Number(cs) === 1) ? 'Active' : 'Inactive';
                return item;
            }

            const statuses = item.TbShippmentStatuses || item.tbShippmentStatuses || item.shippmentStatuses || item.statuses;
            if (Array.isArray(statuses) && statuses.length > 0) {
                const latest = statuses[0];
                const st = (latest.CurrentState !== undefined) ? latest.CurrentState : (latest.currentState !== undefined ? latest.currentState : null);
                if (st !== null && st !== undefined) {
                    item.Status = (Number(st) === 1) ? 'Active' : 'Inactive';
                    return item;
                }
                item.Status = latest.Notes || latest.notes || latest.Description || latest.description || null;
            }

            return item;
        },

        // ✅ UPDATED: Now uses ApiClient.delete with useJwt=true
        // Soft delete (Admin only). Keeps the old { success, message, data } result shape.
        delete: function (id) {
            return this._transition(id, 'delete').then(p => ({
                success: !!(p?.isSuccess || p?.IsSuccess || p?.success || p?.Success),
                message: p?.message || p?.Message || 'Deleted',
                data: p?.data || p?.Data || null
            }));
        },

        // Compatibility wrapper: older scripts still call changeStatus(id, payloadOrState).
        // It now picks the matching per-status endpoint, so no page script has to change.
        //   - a number (3..6)            -> approve / ready / shipped / delivered
        //   - an object with CurrentState 3..6 -> same
        //   - any other object (edit form)     -> update
        changeStatus: function (id, newStateOrPayload) {
            if (!id) return Promise.reject(new Error('Invalid id'));

            const isObject = newStateOrPayload && typeof newStateOrPayload === 'object';
            const state = Number(isObject ? newStateOrPayload.CurrentState : newStateOrPayload);

            switch (state) {
                case this.STATE.Approved: return this.approved(id);
                case this.STATE.ReadyForShipping:
                    return this.ready(id, isObject ? newStateOrPayload : null);
                case this.STATE.Shipped: return this.shipped(id);
                case this.STATE.Delivered: return this.delivered(id);
                default:
                    if (isObject) return this.update(id, newStateOrPayload);   // the edit form
                    return Promise.reject(new Error('Use updateStatus() for state ' + newStateOrPayload));
            }
        },

        getPaged: function (page = 1, pageSize = 10, sortBy = 'CreatedDate', sortDir = 'desc') {
            const url = `${this.apiListUrl}/paged?page=${encodeURIComponent(page)}&pageSize=${encodeURIComponent(pageSize)}&sortBy=${encodeURIComponent(sortBy)}&sortDir=${encodeURIComponent(sortDir)}`;
            return this._getJson(url)  // ✅ Uses _getJson which now includes JWT
                .then(payload => {
                    const paged = (payload && (payload.Data || payload.data)) ? (payload.Data || payload.data) : payload;
                    if (!paged) return paged;

                    const itemsRaw = paged.Items || paged.items || [];
                    const items = Array.isArray(itemsRaw) ? itemsRaw.map(it => this._ensureStatus(it)) : itemsRaw;

                    return Object.assign({}, paged, { Items: items });
                });
        },

        getAll: function () {
            return this._getJson(this.apiListUrl)  // ✅ Uses _getJson which now includes JWT
                .then(payload => {
                    const data = this._extractData(payload) || [];
                    if (!Array.isArray(data)) return data;
                    return data.map(it => this._ensureStatus(it));
                });
        },

        // ✅ UPDATED: Now uses _getJson helper with JWT support
        getById: function (id) {
            const url = `${this.apiListUrl}/${encodeURIComponent(id)}`;
            return this._getJson(url)  // ✅ CHANGED: Use _getJson instead of fetch
                .then(payload => {
                    return payload && (payload.Data || payload.data) ? (payload.Data || payload.data) : payload;
                });
        },

        create: function (shipmentDto) {
           
            return this._postJson(this.apiCreateUrl, shipmentDto)  // ✅ Uses _postJson which now includes JWT
                .then(payload => {
                   
                    return payload;
                });
        },
        // Edit a shipment. The form still builds the big DTO, but the API now accepts only the editable
        // fields (UpdateShipmentRequest). This function sends just those, so tracking number, carrier,
        // payment and audit fields never leave the browser. The server forces the status to Updated.
        update: function (id, shipmentDto) {
            const EMPTY_GUID = '00000000-0000-0000-0000-000000000000';
            const d = shipmentDto || {};

            // Sender and receiver share the same shape; only the name field differs.
            const toParty = function (party, name) {
                const p = party || {};
                return {
                    Name: name || '',
                    Contact: p.Contact || '',
                    Phone: p.Phone || '',
                    Email: p.Email || '',
                    CountryId: p.CountryId || EMPTY_GUID,
                    CityId: p.CityId || EMPTY_GUID,
                    Address: p.Address || '',
                    OtherAddress: p.OtherAddress || '',
                    PostalCode: p.PostalCode || '',
                    IsDefault: !!p.IsDefault
                };
            };

            const request = {
                ShippingDate: d.ShippingDate,
                ShippingTypeId: d.ShippingTypeId,
                ShipingPackgingId: d.ShipingPackgingId,
                Width: d.Width,
                Height: d.Height,
                Weight: d.Weight,
                Length: d.Length,
                PackageValue: d.PackageValue,
                Sender: toParty(d.UserSender, d.UserSender && d.UserSender.SenderName),
                Receiver: toParty(d.UserReceiver, d.UserReceiver && d.UserReceiver.ReceiverName)
            };

            return this._transition(id, 'update', request);
        },

        approved: function (id) {
            return this._transition(id, 'approve');
        },

        // without DeliveryDate time 
        ready: function (id, payloadOrCarrierId) {
            if (!id) return Promise.reject(new Error('Invalid id'));

            let carrierId = null;
            if (payloadOrCarrierId && typeof payloadOrCarrierId === 'object') {
                carrierId = payloadOrCarrierId.CarrierId || payloadOrCarrierId.carrierId || null;
            } else if (payloadOrCarrierId) {
                carrierId = payloadOrCarrierId;
            }

            const qs = carrierId ? `?carrierId=${encodeURIComponent(carrierId)}` : '';
            const relativeUrl = `${this.apiListUrl}/${encodeURIComponent(id)}/ready${qs}`;
            

            if (typeof ApiClient !== 'undefined' && typeof ApiClient.postJson === 'function') {
                return ApiClient.postJson(relativeUrl, null, true)  // ✅ CHANGED: false → true for JWT
                    .then(resp => {
                        console.debug('ShipmentApiClient.ready response (via ApiClient):', resp);
                        return resp;
                    });
            }

            const headers = Object.assign({ Accept: 'application/json' }, this._getAntiForgeryHeaders());
            return fetch(relativeUrl, { method: 'POST', credentials: 'include', headers })
                .then(async resp => {
                    const text = await resp.text().catch(() => null);
                    let json = null;
                    try { json = text ? JSON.parse(text) : null; } catch { json = null; }
                    if (resp.ok) {
                        console.debug('ShipmentApiClient.ready response (fetch):', json ?? {});
                        return json ?? {};
                    }
                    const err = new Error('Request failed: ' + resp.status);
                    err.status = resp.status;
                    err.responseJSON = json || null;
                    err.responseText = text || null;
                    throw err;
                });
        },

        // Hits /ChangeStatus endpoint with minimal body { Id, CurrentState: 4, CarrierId }
        // Old name kept: "ready with a minimal body" is now just the ready endpoint.
        readyGeneric: function (id, payloadOrCarrierId) {
            return this.ready(id, payloadOrCarrierId);
        },

        delivered: function (id) {
            return this._transition(id, 'delivered');
        },

        cancel: function (id, reason) {
            return this._transition(id, 'cancel', { reason: reason || '' });
        },

        returned: function (id, reason) {
            return this._transition(id, 'return', { reason: reason || '' });
        },

        // Compatibility wrapper for UpdateStatus.js / adminActionsMinimal:
        // Deleted=0, Ready=4, Shipped=5, Delivered=6, Cancelled=7, Returned=8 (+ Approved=3).
        updateStatus: function (id, newState, reason = null) {
            switch (Number(newState)) {
                case this.STATE.Deleted: return this._transition(id, 'delete');
                case this.STATE.Approved: return this.approved(id);
                case this.STATE.ReadyForShipping: return this.ready(id, null);
                case this.STATE.Shipped: return this.shipped(id);
                case this.STATE.Delivered: return this.delivered(id);
                case this.STATE.Cancelled: return this.cancel(id, reason);
                case this.STATE.Returned: return this.returned(id, reason);
                default: return Promise.reject(new Error('Unsupported status: ' + newState));
            }
        },

        shipped: function (id) {
            if (!id) return Promise.reject(new Error('Invalid id'));

            const relativeUrl = `${this.apiListUrl}/${encodeURIComponent(id)}/shipped`;

            // ✅ DEBUG: Log the exact URL being called
           

            if (typeof ApiClient !== 'undefined' && typeof ApiClient.postJson === 'function') {
                
                return ApiClient.postJson(relativeUrl, null, true)  // ✅ false for cookies
                    .then(resp => {
                        
                        return resp;
                    })
                    .catch(err => {
                        
                        throw err;
                    });
            }

            const headers = Object.assign({ Accept: 'application/json' }, this._getAntiForgeryHeaders());
            

            return fetch(relativeUrl, {
                method: 'POST',
                credentials: 'include',  // ✅ Send cookies
                headers
            })
                .then(async resp => {
                    const text = await resp.text().catch(() => null);
                    

                    let json = null;
                    try { json = text ? JSON.parse(text) : null; } catch { json = null; }

                    if (resp.ok) {
                        
                        return json ?? {};
                    }

                    
                    const err = new Error('Request failed: ' + resp.status);
                    err.status = resp.status;
                    err.responseJSON = json || null;
                    err.responseText = text || null;
                    throw err;
                });
        }
       
    };

    return client;
})();

window.ShipmentApiClient = ShipmentApiClient;


















// /* eslint-disable no-undef */

// // ShipmentApiClient: thin adapter that reuses ApiClient and normalizes responses.
// // ✅ UPDATED: All WebApi calls now pass useJwt=true for Bearer token authentication

// const ShipmentApiClient = (function () {
//     'use strict';

//     const client = {
//         apiListUrl: 'api/Shipments',
//         apiCreateUrl: 'api/Shipments/Create',

//         _getAntiForgeryHeaders() {
//             if (typeof ApiClient !== 'undefined' && typeof ApiClient.getAntiForgeryHeaders === 'function') {
//                 try { return ApiClient.getAntiForgeryHeaders(); } catch { /* ignore */ }
//             }
//             const tokenEl = document.querySelector('input[name="__RequestVerificationToken"]');
//             return tokenEl && tokenEl.value ? { 'RequestVerificationToken': tokenEl.value } : {};
//         },

//         normalizeResponse: function (payload) {
//             if (payload === null || payload === undefined) return { success: true, message: null, data: null, errors: null, raw: payload };
//             const success = !!(payload === true || payload === 'true' || payload?.IsSuccess === true || payload?.isSuccess === true || payload?.success === true || payload?.Success === true);
//             const message = payload?.Message || payload?.message || payload?.Title || payload?.title || null;
//             const data = payload?.Data ?? payload?.data ?? payload;
//             const errors = payload?.Errors || payload?.errors || null;
//             return { success, message, data, errors, raw: payload };
//         },

//         // ✅ UPDATED: Now passes useJwt=true to attach Bearer token
//         _getJson: function (url) {
//             if (typeof ApiClient !== 'undefined' && typeof ApiClient.getJson === 'function') {
//                 return ApiClient.getJson(url, true);  // ✅ CHANGED: Added true for JWT
//             }
//             return fetch(url, { credentials: 'include' })
//                 .then(resp => {
//                     if (resp.ok) return resp.json().catch(() => ({}));
//                     return resp.json().then(err => Promise.reject(err));
//                 });
//         },

//         // ✅ UPDATED: Now passes useJwt=true to attach Bearer token
//         _postJson: function (url, payload) {
//             if (typeof ApiClient !== 'undefined' && typeof ApiClient.postJson === 'function') {
//                 return ApiClient.postJson(url, payload, true);  // ✅ CHANGED: Added true for JWT
//             }
//             const headers = Object.assign({ 'Content-Type': 'application/json' }, this._getAntiForgeryHeaders());
//             return fetch(url, {
//                 method: 'POST',
//                 headers: headers,
//                 body: payload !== null && payload !== undefined ? JSON.stringify(payload) : null,
//                 credentials: 'include'
//             }).then(async resp => {
//                 const text = await resp.text().catch(() => null);
//                 let json = null;
//                 try { json = text ? JSON.parse(text) : null; } catch { json = null; }

//                 if (resp.ok) return json ?? {};
//                 const err = new Error('Request failed: ' + resp.status);
//                 err.status = resp.status;
//                 err.responseJSON = json || null;
//                 err.responseText = text || null;
//                 throw err;
//             });
//         },

//         // ✅ UPDATED: Now passes useJwt=true to attach Bearer token
//         _putJson: function (url, payload) {
//             if (typeof ApiClient !== 'undefined' && typeof ApiClient.request === 'function') {
//                 return ApiClient.request('PUT', url, payload, true).then(r => r.response);  // ✅ CHANGED: Added true for JWT
//             }
//             const headers = Object.assign({ 'Content-Type': 'application/json' }, this._getAntiForgeryHeaders());

//             return fetch(url, {
//                 method: 'PUT',
//                 headers: headers,
//                 credentials: 'include',
//                 body: payload !== null && payload !== undefined ? JSON.stringify(payload) : null
//             }).then(async resp => {
//                 const text = await resp.text().catch(() => null);
//                 let json = null;
//                 try { json = text ? JSON.parse(text) : null; } catch { json = null; }

//                 if (resp.ok) return json ?? {};
//                 const err = new Error('Request failed: ' + resp.status);
//                 err.status = resp.status;
//                 err.responseJSON = json || null;
//                 err.responseText = text || null;
//                 throw err;
//             });
//         },

//         update: function (id, shipmentDto) {
//             if (!id) return Promise.reject(new Error('Invalid id'));
//             const url = `${this.apiListUrl}/${encodeURIComponent(id)}`;

//             console.debug('ShipmentApiClient.update: PUT', url, shipmentDto);
//             return this._putJson(url, shipmentDto)  // ✅ Uses _putJson which now includes JWT
//                 .then(payload => {
                    
//                     return payload;
//                 });
//         },

//         _extractData(payload) {
//             if (payload === null || payload === undefined) return [];
//             if (Array.isArray(payload)) return payload;
//             if (payload.Data || payload.data) return payload.Data || payload.data;
//             if (payload.IsSuccess || payload.isSuccess || payload.success) {
//                 return payload.Data || payload.data || [];
//             }
//             return payload;
//         },

//         _ensureStatus(item) {
//             if (item === null || item === undefined) return item;
//             if (item.Status || item.status) {
//                 item.Status = item.Status || item.status;
//                 return item;
//             }

//             const cs = (item.CurrentState !== undefined) ? item.CurrentState : (item.currentState !== undefined ? item.currentState : null);
//             if (cs !== null && cs !== undefined) {
//                 item.Status = (Number(cs) === 1) ? 'Active' : 'Inactive';
//                 return item;
//             }

//             const statuses = item.TbShippmentStatuses || item.tbShippmentStatuses || item.shippmentStatuses || item.statuses;
//             if (Array.isArray(statuses) && statuses.length > 0) {
//                 const latest = statuses[0];
//                 const st = (latest.CurrentState !== undefined) ? latest.CurrentState : (latest.currentState !== undefined ? latest.currentState : null);
//                 if (st !== null && st !== undefined) {
//                     item.Status = (Number(st) === 1) ? 'Active' : 'Inactive';
//                     return item;
//                 }
//                 item.Status = latest.Notes || latest.notes || latest.Description || latest.description || null;
//             }

//             return item;
//         },

//         // ✅ UPDATED: Now uses ApiClient.delete with useJwt=true
//         delete: function (id) {
//             if (!id) return Promise.reject(new Error('Invalid id'));
//             const relativeUrl = `${this.apiListUrl}/${encodeURIComponent(id)}`;

//             if (typeof ApiClient !== 'undefined' && typeof ApiClient.delete === 'function') {
//                 return ApiClient.delete(relativeUrl, true)  // ✅ CHANGED: Added true for JWT
//                     .then(payload => {
//                         const p = payload ?? null;
//                         const success = (p === null || p === undefined) || !!(p.isSuccess || p.IsSuccess || p.success || p.Success);
//                         const message = p?.message || p?.Message || (success ? 'Deleted' : 'Delete returned no message');
//                         const data = p?.data || p?.Data || null;
//                         return { success, message, data };
//                     })
//                     .catch(async err => {
//                         if (err && (err.status === 404 || err.status === 405)) {
//                             const fallbackUrl = `${this.apiListUrl}/${encodeURIComponent(id)}/changestatus?newState=0`;
//                             const fb = await this._postJson(fallbackUrl, null);  // ✅ Uses _postJson with JWT
//                             return {
//                                 success: !!(fb?.isSuccess || fb?.IsSuccess || fb?.success || fb?.Success),
//                                 message: fb?.message || fb?.Message || 'Status changed (fallback)',
//                                 data: fb?.data || fb?.Data || null
//                             };
//                         }
//                         throw err;
//                     });
//             }

//             // Fallback implementation remains the same
//             const headers = Object.assign({ Accept: 'application/json' }, this._getAntiForgeryHeaders());
//             const url = `${this.apiListUrl}/${encodeURIComponent(id)}`;
//             return fetch(url, { method: 'DELETE', credentials: 'same-origin', headers })
//                 .then(async resp => {
//                     const text = await resp.text().catch(() => null);
//                     let payload = null;
//                     try { payload = text ? JSON.parse(text) : null; } catch { payload = null; }

//                     if (!resp.ok) {
//                         if (resp.status === 404 || resp.status === 405) {
//                             const fallbackUrl = `${this.apiListUrl}/${encodeURIComponent(id)}/changestatus?newState=0`;
//                             const fallback = await this._postJson(fallbackUrl, null).catch(e => { throw e; });
//                             return {
//                                 success: !!(fallback?.isSuccess || fallback?.IsSuccess || fallback?.success || fallback?.Success),
//                                 message: fallback?.message || fallback?.Message || 'Status changed (fallback)',
//                                 data: fallback?.data || fallback?.Data || null
//                             };
//                         }

//                         const err = new Error('Delete failed: ' + resp.status);
//                         err.status = resp.status;
//                         err.body = text;
//                         throw err;
//                     }

//                     const message = payload?.message || payload?.Message || 'Deleted';
//                     const success = !!(payload?.isSuccess || payload?.IsSuccess || payload?.success || payload?.Success) || payload === null;
//                     return { success, message, data: payload?.data ?? payload?.Data ?? null };
//                 })
//                 .catch(async ex => {
//                     try {
//                         const fallbackUrl = `${this.apiListUrl}/${encodeURIComponent(id)}/changestatus?newState=0`;
//                         const fallback = await this._postJson(fallbackUrl, null);
//                         return {
//                             success: !!(fallback?.isSuccess || fallback?.IsSuccess || fallback?.success || fallback?.Success),
//                             message: fallback?.message || fallback?.Message || 'Status changed (fallback)',
//                             data: fallback?.data || fallback?.Data || null
//                         };
//                     } catch (fallbackEx) {
//                         throw ex;
//                     }
//                 });
//         },

//         changeStatus: function (id, newStateOrPayload) {
//             if (!id) return Promise.reject(new Error('Invalid id'));
//             // If a payload object is passed, try posting to id-specific ChangeStatus endpoint first, then fallback
//             if (newStateOrPayload && typeof newStateOrPayload === 'object') {
//                 const relativeUrlId = `${this.apiListUrl}/${encodeURIComponent(id)}/ChangeStatus`;
//                 const relativeUrl = `${this.apiListUrl}/ChangeStatus`;
//                 if (typeof ApiClient !== 'undefined' && typeof ApiClient.postJson === 'function') {
//                     return ApiClient.postJson(relativeUrlId, newStateOrPayload, true)
//                         .catch(err => {
//                             // if id-specific endpoint not found, fallback to non-id endpoint
//                             if (err && (err.status === 404 || err.status === 405)) return ApiClient.postJson(relativeUrl, newStateOrPayload, true);
//                             throw err;
//                         })
//                         .then(resp => resp);
//                 }
//                 // fallback fetch path: try id-specific then non-id
//                 return this._postJson(relativeUrlId, newStateOrPayload).catch(err => {
//                     if (err && err.status === 404) return this._postJson(relativeUrl, newStateOrPayload);
//                     throw err;
//                 });
//             }

//             // Otherwise treat second argument as a primitive newState and send as query string
//             const url = `${this.apiListUrl}/${encodeURIComponent(id)}/changestatus?newState=${encodeURIComponent(newStateOrPayload)}`;
//             if (typeof ApiClient !== 'undefined' && typeof ApiClient.postJson === 'function') {
//                 return ApiClient.postJson(url, null, true).then(resp => resp);
//             }
//             return this._postJson(url, null);  // uses JWT-enabled helper
//         },

//         getPaged: function (page = 1, pageSize = 10, sortBy = 'CreatedDate', sortDir = 'desc') {
//             const url = `${this.apiListUrl}/paged?page=${encodeURIComponent(page)}&pageSize=${encodeURIComponent(pageSize)}&sortBy=${encodeURIComponent(sortBy)}&sortDir=${encodeURIComponent(sortDir)}`;
//             return this._getJson(url)  // ✅ Uses _getJson which now includes JWT
//                 .then(payload => {
//                     const paged = (payload && (payload.Data || payload.data)) ? (payload.Data || payload.data) : payload;
//                     if (!paged) return paged;

//                     const itemsRaw = paged.Items || paged.items || [];
//                     const items = Array.isArray(itemsRaw) ? itemsRaw.map(it => this._ensureStatus(it)) : itemsRaw;

//                     return Object.assign({}, paged, { Items: items });
//                 });
//         },

//         getAll: function () {
//             return this._getJson(this.apiListUrl)  // ✅ Uses _getJson which now includes JWT
//                 .then(payload => {
//                     const data = this._extractData(payload) || [];
//                     if (!Array.isArray(data)) return data;
//                     return data.map(it => this._ensureStatus(it));
//                 });
//         },

//         // ✅ UPDATED: Now uses _getJson helper with JWT support
//         getById: function (id) {
//             const url = `${this.apiListUrl}/${encodeURIComponent(id)}`;
//             return this._getJson(url)  // ✅ CHANGED: Use _getJson instead of fetch
//                 .then(payload => {
//                     return payload && (payload.Data || payload.data) ? (payload.Data || payload.data) : payload;
//                 });
//         },

//         create: function (shipmentDto) {
           
//             return this._postJson(this.apiCreateUrl, shipmentDto)  // ✅ Uses _postJson which now includes JWT
//                 .then(payload => {
                   
//                     return payload;
//                 });
//         },


//         approved: function (id, shipmentDto) {
//             if (!id) return Promise.reject(new Error('Invalid id'));
//             const relativeUrl = `${this.apiListUrl}/${encodeURIComponent(id)}/approved`;

//             if (typeof ApiClient !== 'undefined' && typeof ApiClient.postJson === 'function') {
//                 return ApiClient.postJson(relativeUrl, shipmentDto, true)
//                     .then(resp => resp);
//             }

//             const headers = Object.assign({ 'Content-Type': 'application/json' }, this._getAntiForgeryHeaders());
//             return fetch(relativeUrl, {
//                 method: 'POST',
//                 credentials: 'include',
//                 headers,
//                 body: shipmentDto ? JSON.stringify(shipmentDto) : null
//             }).then(async resp => {
//                 const text = await resp.text().catch(() => null);
//                 let json = null;
//                 try { json = text ? JSON.parse(text) : null; } catch { json = null; }
//                 if (resp.ok) {
//                     console.debug('ShipmentApiClient.approved response (fetch):', json ?? {});
//                     return json ?? {};
//                 }
//                 const err = new Error('Request failed: ' + resp.status);
//                 err.status = resp.status;
//                 err.responseJSON = json || null;
//                 err.responseText = text || null;
//                 throw err;
//             });
//         },

//         // without DeliveryDate time 
//         ready: function (id, payloadOrCarrierId) {
//             if (!id) return Promise.reject(new Error('Invalid id'));

//             let carrierId = null;
//             if (payloadOrCarrierId && typeof payloadOrCarrierId === 'object') {
//                 carrierId = payloadOrCarrierId.CarrierId || payloadOrCarrierId.carrierId || null;
//             } else if (payloadOrCarrierId) {
//                 carrierId = payloadOrCarrierId;
//             }

//             const qs = carrierId ? `?carrierId=${encodeURIComponent(carrierId)}` : '';
//             const relativeUrl = `${this.apiListUrl}/${encodeURIComponent(id)}/ready${qs}`;
            

//             if (typeof ApiClient !== 'undefined' && typeof ApiClient.postJson === 'function') {
//                 return ApiClient.postJson(relativeUrl, null, true)  // ✅ CHANGED: false → true for JWT
//                     .then(resp => {
//                         console.debug('ShipmentApiClient.ready response (via ApiClient):', resp);
//                         return resp;
//                     });
//             }

//             const headers = Object.assign({ Accept: 'application/json' }, this._getAntiForgeryHeaders());
//             return fetch(relativeUrl, { method: 'POST', credentials: 'include', headers })
//                 .then(async resp => {
//                     const text = await resp.text().catch(() => null);
//                     let json = null;
//                     try { json = text ? JSON.parse(text) : null; } catch { json = null; }
//                     if (resp.ok) {
//                         console.debug('ShipmentApiClient.ready response (fetch):', json ?? {});
//                         return json ?? {};
//                     }
//                     const err = new Error('Request failed: ' + resp.status);
//                     err.status = resp.status;
//                     err.responseJSON = json || null;
//                     err.responseText = text || null;
//                     throw err;
//                 });
//         },

//         // Hits /ChangeStatus endpoint with minimal body { Id, CurrentState: 4, CarrierId }
//         readyGeneric: function (id, payloadOrCarrierId) {
//             if (!id) return Promise.reject(new Error('Invalid id'));

//             let carrierId = null;
//             if (payloadOrCarrierId && typeof payloadOrCarrierId === 'object') {
//                 carrierId = payloadOrCarrierId.CarrierId || payloadOrCarrierId.carrierId || null;
//             } else if (payloadOrCarrierId) {
//                 carrierId = payloadOrCarrierId;
//             }

//             // Build minimal body — ChangeStatus requires [FromBody] ShippmentDto (non-null)
//             const body = { Id: id, CurrentState: 4, CarrierId: carrierId || null };
//             const relativeUrl = `${this.apiListUrl}/${encodeURIComponent(id)}/ChangeStatus`;

//             if (typeof ApiClient !== 'undefined' && typeof ApiClient.postJson === 'function') {
//                 return ApiClient.postJson(relativeUrl, body, true)
//                     .then(resp => {
//                         console.debug('ShipmentApiClient.readyGeneric response (via ApiClient):', resp);
//                         return resp;
//                     });
//             }

//             const headers = Object.assign({ 'Content-Type': 'application/json' }, this._getAntiForgeryHeaders());
//             return fetch(relativeUrl, {
//                 method: 'POST',
//                 credentials: 'include',
//                 headers,
//                 body: JSON.stringify(body)
//             })
//                 .then(async resp => {
//                     const text = await resp.text().catch(() => null);
//                     let json = null;
//                     try { json = text ? JSON.parse(text) : null; } catch { json = null; }
//                     if (resp.ok) {
//                         console.debug('ShipmentApiClient.readyGeneric response (fetch):', json ?? {});
//                         return json ?? {};
//                     }
//                     const err = new Error('Request failed: ' + resp.status);
//                     err.status = resp.status;
//                     err.responseJSON = json || null;
//                     err.responseText = text || null;
//                     throw err;
//                 });
//         },



//         // Calls POST /api/Shipments/{id}/UpdateStatus?newState=N
//         // Serves: Deleted=0, Shipped=5, Delivered=6, Cancelled=7, Returned=8
//         updateStatus: function (id, newState, reason = null) {
//             if (!id) return Promise.reject(new Error('Invalid id'));

//             // ✅ Build URL with optional reason parameter
//             let relativeUrl = `${this.apiListUrl}/${encodeURIComponent(id)}/UpdateStatus?newState=${encodeURIComponent(newState)}`;
//             if (reason) {
//                 relativeUrl += `&reason=${encodeURIComponent(reason)}`;
//             }

//             if (typeof ApiClient !== 'undefined' && typeof ApiClient.postJson === 'function') {
//                 return ApiClient.postJson(relativeUrl, null, true)
//                     .then(resp => {
//                         console.debug('ShipmentApiClient.updateStatus response:', resp);
//                         return resp;
//                     });
//             }

//             const headers = Object.assign({ Accept: 'application/json' }, this._getAntiForgeryHeaders());
//             return fetch(relativeUrl, { method: 'POST', credentials: 'include', headers })
//                 .then(async resp => {
//                     const text = await resp.text().catch(() => null);
//                     let json = null;
//                     try { json = text ? JSON.parse(text) : null; } catch { json = null; }
//                     if (resp.ok) return json ?? {};
//                     const err = new Error('Request failed: ' + resp.status);
//                     err.status = resp.status;
//                     err.responseJSON = json || null;
//                     err.responseText = text || null;
//                     throw err;
//                 });
//         },
    

//         shipped: function (id) {
//             if (!id) return Promise.reject(new Error('Invalid id'));

//             const relativeUrl = `${this.apiListUrl}/${encodeURIComponent(id)}/shipped`;

//             // ✅ DEBUG: Log the exact URL being called
           

//             if (typeof ApiClient !== 'undefined' && typeof ApiClient.postJson === 'function') {
                
//                 return ApiClient.postJson(relativeUrl, null, true)  // ✅ false for cookies
//                     .then(resp => {
                        
//                         return resp;
//                     })
//                     .catch(err => {
                        
//                         throw err;
//                     });
//             }

//             const headers = Object.assign({ Accept: 'application/json' }, this._getAntiForgeryHeaders());
            

//             return fetch(relativeUrl, {
//                 method: 'POST',
//                 credentials: 'include',  // ✅ Send cookies
//                 headers
//             })
//                 .then(async resp => {
//                     const text = await resp.text().catch(() => null);
                    

//                     let json = null;
//                     try { json = text ? JSON.parse(text) : null; } catch { json = null; }

//                     if (resp.ok) {
                        
//                         return json ?? {};
//                     }

                    
//                     const err = new Error('Request failed: ' + resp.status);
//                     err.status = resp.status;
//                     err.responseJSON = json || null;
//                     err.responseText = text || null;
//                     throw err;
//                 });
//         }
       
//     };

//     return client;
// })();

// window.ShipmentApiClient = ShipmentApiClient;



