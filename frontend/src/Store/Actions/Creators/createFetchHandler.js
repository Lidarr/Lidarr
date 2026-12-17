import { batchActions } from 'redux-batched-actions';
import createAjaxRequest from 'Utilities/createAjaxRequest';
import { set, update, updateItem } from '../baseActions';

export default function createFetchHandler(section, url) {
  return function(getState, payload, dispatch) {
    let isCancelled = false;
    let isComplete = false;

    dispatch(set({ section, isFetching: true }));

    const {
      id,
      ...otherPayload
    } = payload;

    const { request, abortRequest } = createAjaxRequest({
      url: id == null ? url : `${url}/${id}`,
      data: otherPayload,
      traditional: true
    });

    request.done((data) => {
      if (isCancelled) {
        return;
      }

      isComplete = true;

      dispatch(batchActions([
        id == null ? update({ section, data }) : updateItem({ section, ...data }),

        set({
          section,
          isFetching: false,
          isPopulated: true,
          error: null
        })
      ]));
    });

    request.fail((xhr) => {
      if (isCancelled) {
        return;
      }

      isComplete = true;

      dispatch(set({
        section,
        isFetching: false,
        isPopulated: false,
        error: xhr.aborted ? null : xhr
      }));
    });

    return () => {
      if (isCancelled || isComplete) {
        return;
      }

      // Invalidate callbacks before aborting: a response may already be queued.
      isCancelled = true;
      abortRequest();

      dispatch(set({
        section,
        isFetching: false,
        isPopulated: false,
        error: null
      }));
    };
  };
}
