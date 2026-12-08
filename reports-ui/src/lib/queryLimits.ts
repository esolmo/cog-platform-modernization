/**
 * The longest text the report queries accept. They match reports-service's ReportQueryRules,
 * which takes them from the legacy procedures' parameters (@LoginId VARCHAR(20), @Search VARCHAR(10));
 * the service refuses longer text with a 400, so the inputs stop there.
 */
export const MAX_LOGIN_ID_LENGTH = 20;
export const MAX_SEARCH_LENGTH = 10;
